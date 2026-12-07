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
            var checks = Fill(batch, target.Binder, ref writes, first);

            target.Connection.OpenFor(batch);
            sent = true;
            batch.ExecuteNonQuery();

            // Here a stale write means the batch committed the others: the outcome is not known to be
            // all-or-nothing, so it settles as an unknown outcome and discards the session.
            checks.Verify(batch);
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
            var checks = Fill(batch, target.Binder, ref writes, first);

            await target.Connection.OpenForAsync(batch, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            sent = true;
            await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            checks.Verify(batch);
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
}
