using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// One command per write, in a transaction: the user's, or the implicit one it begins before the
/// first write. The path for a driver that cannot batch, and for a single write inside the user's
/// transaction. A failure is the session's to settle: it rolls the implicit transaction back, or
/// makes the user's rollback-only.
/// </summary>
internal sealed class StatementsInTransaction<TWrites> : WriteExecution<TWrites>
    where TWrites : struct, IPendingWrites
{
    private readonly bool _readsVersions;

    private StatementsInTransaction(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static StatementsInTransaction<TWrites> Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the version a write returns (ADR-0016).</summary>
    private static StatementsInTransaction<TWrites> Reading { get; } = new(readsVersions: true);

    public override WriteExecution<TWrites> ReadingVersions => Reading;

    public override void Execute(IWriteTarget target, ref TWrites writes, in PendingWrite first)
    {
        target.ImplicitTransaction.EnsureStarted();

        var write = first;

        do
        {
            using var command = target.Connection.CreateCommand();

            Prepare(command, write, target.Binder);
            target.Connection.OpenFor(command);
            target.BeforeSend();
            target.Connection.BeginStatement(command);

            if (_readsVersions && write.Source.ReturnsVersion(write.Kind))
            {
                VerifyReturned(write, ReadReturned(target, command, write.Source));
            }
            else
            {
                write.Source.VerifyAffected(write, ExecuteNonQuery(target, command));
            }

            write = writes.Next();
        } while (write.Exists);
    }

    /// <summary>Runs a write that returns its version, observed as one statement.</summary>
    private static ReturnedVersion ReadReturned(
        IWriteTarget target,
        DbCommand command,
        WriteSource source
    )
    {
        try
        {
            var returned = source.ReadsOwnRows
                ? ReturnedVersion.ReadRowsFrom(command, source)
                : ReturnedVersion.ReadFrom(command);

            target.Connection.EndStatement(returned.Affected);

            return returned;
        }
        catch (Exception failure) when (target.Connection.FailStatement(command, failure))
        {
            // Never entered: FailStatement only observes (ADR-0028, Decision 1).
            throw;
        }
    }

    /// <summary>Runs a write, observed as one statement.</summary>
    private static int ExecuteNonQuery(IWriteTarget target, DbCommand command)
    {
        try
        {
            var affected = command.ExecuteNonQuery();

            target.Connection.EndStatement(affected);

            return affected;
        }
        catch (Exception failure) when (target.Connection.FailStatement(command, failure))
        {
            // Never entered: FailStatement only observes (ADR-0028, Decision 1).
            throw;
        }
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        TWrites writes,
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

                target.BeforeSend();
                target.Connection.BeginStatement(command);

                if (_readsVersions && write.Source.ReturnsVersion(write.Kind))
                {
                    ReturnedVersion returned;

                    try
                    {
                        returned = write.Source.ReadsOwnRows
                            ? await ReturnedVersion
                                .ReadRowsFromAsync(command, write.Source, cancellationToken)
                                .ConfigureAwait(false)
                            : await ReturnedVersion
                                .ReadFromAsync(command, cancellationToken)
                                .ConfigureAwait(false);

                        target.Connection.EndStatement(returned.Affected);
                    }
                    catch (Exception failure)
                        when (target.Connection.FailStatement(command, failure))
                    {
                        // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                        throw;
                    }

                    VerifyReturned(write, returned);
                }
                else
                {
                    int affected;

                    try
                    {
                        affected = await command
                            .ExecuteNonQueryAsync(cancellationToken)
                            .ConfigureAwait(false);

                        target.Connection.EndStatement(affected);
                    }
                    catch (Exception failure)
                        when (target.Connection.FailStatement(command, failure))
                    {
                        // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                        throw;
                    }

                    write.Source.VerifyAffected(write, affected);
                }
            }

            write = writes.Next();
        } while (write.Exists);
    }
}
