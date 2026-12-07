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
    private StatementsInTransaction() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static StatementsInTransaction Instance { get; } = new();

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
            write.Tracker.VerifyAffected(write, command.ExecuteNonQuery());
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

                var affected = await command
                    .ExecuteNonQueryAsync(cancellationToken)
                    .ConfigureAwait(false);

                write.Tracker.VerifyAffected(write, affected);
            }

            write = writes.Next();
        } while (write.Exists);
    }
}
