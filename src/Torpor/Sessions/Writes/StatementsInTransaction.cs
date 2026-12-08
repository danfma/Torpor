using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// One command per write, in a transaction: the user's, or the implicit one it begins before the
/// first write. The path for a driver that cannot batch, and for a single write inside the user's
/// transaction. A failure is the session's to settle: it rolls the implicit transaction back, or
/// makes the user's rollback-only.
/// </summary>
internal sealed class StatementsInTransaction : WriteExecution
{
    private readonly bool _readsVersions;

    private StatementsInTransaction(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static StatementsInTransaction Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the version a write returns (ADR-0015).</summary>
    private static StatementsInTransaction Reading { get; } = new(readsVersions: true);

    public override WriteExecution ReadingVersions => Reading;

    public override void Execute(
        IWriteTarget target,
        ref PendingWriteCursor writes,
        in PendingWrite first
    )
    {
        target.ImplicitTransaction.EnsureStarted();

        var write = first;

        do
        {
            using var command = target.Connection.CreateCommand();

            Prepare(command, write, target.Binder);
            target.Connection.OpenFor(command);

            if (_readsVersions && write.Tracker.ReturnsVersion(write.Kind))
            {
                VerifyReturned(write, ReturnedVersion.ReadFrom(command));
            }
            else
            {
                write.Tracker.VerifyAffected(write, command.ExecuteNonQuery());
            }

            write = writes.Next();
        } while (write.Exists);
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        PendingWriteCursor writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        await target
            .ImplicitTransaction.EnsureStartedAsync(cancellationToken)
            .ConfigureAwait(false);

        var write = first;

        do
        {
            var command = target.Connection.CreateCommand();

            await using (command.ConfigureAwait(false))
            {
                Prepare(command, write, target.Binder);

                await target
                    .Connection.OpenForAsync(command, cancellationToken)
                    .ConfigureAwait(false);

                if (_readsVersions && write.Tracker.ReturnsVersion(write.Kind))
                {
                    VerifyReturned(
                        write,
                        await ReturnedVersion
                            .ReadFromAsync(command, cancellationToken)
                            .ConfigureAwait(false)
                    );
                }
                else
                {
                    var affected = await command
                        .ExecuteNonQueryAsync(cancellationToken)
                        .ConfigureAwait(false);

                    write.Tracker.VerifyAffected(write, affected);
                }
            }

            write = writes.Next();
        } while (write.Exists);
    }
}
