using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Every write in one batch with no transaction around it: one round trip. Chosen only when the
/// provider declares <see cref="Sql.Providers.WriteBatching.Atomic"/>, a guarantee that the driver
/// applies a batch outside a transaction all or nothing (Npgsql sends it behind a single Sync, so
/// PostgreSQL runs it as one implicit transaction). A failed batch is then settled exactly like a
/// single statement in autocommit, by <see cref="AutocommitOutcome"/>: never sent, or rejected by
/// the server on a connection still open, means nothing applied; anything else is an unknown
/// outcome and discards the session. The batch is disposed best-effort once the outcome is decided.
/// </summary>
internal sealed class AtomicBatch : WriteExecution
{
    private AtomicBatch() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static AtomicBatch Instance { get; } = new();

    public override void Execute(
        IWriteTarget target,
        ref PendingWriteCursor writes,
        in PendingWrite first
    )
    {
        var batch = target.Connection.CreateBatch();
        var sent = false;

        try
        {
            RequireNoCheckedWrite(Fill(batch, target.Binder, ref writes, first));

            target.Connection.OpenFor(batch);
            sent = true;
            batch.ExecuteNonQuery();
        }
        catch (Exception failure)
        {
            target.Autocommit.Settle(failure, sent);

            throw;
        }
        finally
        {
            DisposeQuietly(batch);
        }
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        PendingWriteCursor writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        var batch = target.Connection.CreateBatch();
        var sent = false;

        try
        {
            RequireNoCheckedWrite(Fill(batch, target.Binder, ref writes, first));

            await target.Connection.OpenForAsync(batch, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            sent = true;
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            target.Autocommit.Settle(failure, sent);

            throw;
        }
        finally
        {
            await DisposeQuietlyAsync(batch).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A batch outside a transaction cannot undo the other writes of a stale one (0 rows is not an
    /// error), so <c>Session</c> never routes a versioned update or delete here (ADR-0010,
    /// Decision 3). Reaching this is a bug in the session, caught before anything is sent.
    /// </summary>
    private static void RequireNoCheckedWrite(StaleWriteChecks checks)
    {
        if (checks.HasAny)
        {
            throw new InvalidOperationException(
                "A write whose affected rows must be checked reached an atomic batch outside a transaction; the session must send it in the implicit transaction."
            );
        }
    }
}
