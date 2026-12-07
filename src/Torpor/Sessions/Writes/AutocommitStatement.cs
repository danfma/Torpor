using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The flush's only write, as one command in autocommit, where a single statement is atomic on its
/// own: no transaction, one round trip. A failure is settled by <see cref="AutocommitOutcome"/>,
/// knowing whether the statement was sent: a failure before that (the connection did not open, the
/// command could not be prepared, the caller cancelled before it was sent) applied nothing. The
/// command is disposed best-effort once the outcome is decided.
/// </summary>
internal sealed class AutocommitStatement : WriteExecution
{
    private AutocommitStatement() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static AutocommitStatement Instance { get; } = new();

    public override void Execute(
        IWriteTarget target,
        ref PendingWriteCursor writes,
        in PendingWrite first
    )
    {
        var command = target.Connection.CreateCommand();
        var sent = false;
        var affected = 0;

        try
        {
            Prepare(command, first, target.Binder);
            target.Connection.OpenFor(command);
            sent = true;
            affected = command.ExecuteNonQuery();
        }
        catch (Exception failure)
        {
            target.Autocommit.Settle(failure, sent);

            throw;
        }
        finally
        {
            DisposeQuietly(command);
        }

        // Outside the try: a stale write is a known outcome (nothing was written), not a failure that
        // leaves the outcome unknown, so it must not discard the session (ADR-0010, Decision 4).
        first.Tracker.VerifyAffected(first, affected);
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        PendingWriteCursor writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        var command = target.Connection.CreateCommand();
        var sent = false;
        var affected = 0;

        try
        {
            Prepare(command, first, target.Binder);
            await target.Connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            sent = true;
            affected = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            target.Autocommit.Settle(failure, sent);

            throw;
        }
        finally
        {
            await DisposeQuietlyAsync(command).ConfigureAwait(false);
        }

        first.Tracker.VerifyAffected(first, affected);
    }
}
