using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Every write in one batch, in a transaction: the user's, or the implicit one it begins first. The
/// path for a driver whose batch is not all-or-nothing on its own (<c>BEGIN</c>, the batch,
/// <c>COMMIT</c>: three round trips whatever the number of writes, four when a guard phase precedes
/// the rest, ADR-0024), and for any batch inside the user's transaction, which it joins. A failure is
/// the session's to settle, as for <see cref="StatementsInTransaction{TWrites}"/>.
/// </summary>
internal sealed class BatchInTransaction<TWrites> : WriteExecution<TWrites>
    where TWrites : struct, IPendingWrites
{
    private readonly bool _readsVersions;

    private BatchInTransaction(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static BatchInTransaction<TWrites> Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the versions the writes return (ADR-0016).</summary>
    private static BatchInTransaction<TWrites> Reading { get; } = new(readsVersions: true);

    public override WriteExecution<TWrites> ReadingVersions => Reading;

    public override void Execute(IWriteTarget target, ref TWrites writes, in PendingWrite first)
    {
        target.ImplicitTransaction.EnsureStarted();

        var write = first;

        do
        {
            write = ExecuteBatch(target, ref writes, write);
        } while (write.Exists);
    }

    /// <summary>Sends one batch, the guard phase or the rest of the flush, and verifies it.</summary>
    /// <returns>The first write of the next batch, or <c>default</c> when none is left.</returns>
    private PendingWrite ExecuteBatch(
        IWriteTarget target,
        ref TWrites writes,
        in PendingWrite first
    )
    {
        using var batch = target.Connection.CreateBatch();

        var checks = Fill(batch, target.Binder, ref writes, first, _readsVersions, out var next);

        try
        {
            target.Connection.OpenFor(batch);
            target.BeforeSend();
            target.Connection.BeginStatement(batch);

            try
            {
                if (checks.ReadsVersions)
                {
                    ReadBatchVersions(batch, in checks);
                }
                else
                {
                    batch.ExecuteNonQuery();
                }

                checks.CaptureAffected(batch);
                target.Connection.EndStatement(batch);
            }
            catch (Exception failure) when (target.Connection.FailStatement(batch, failure))
            {
                // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                throw;
            }

            VerifyAndRelease(ref checks);
        }
        finally
        {
            checks.Release();
        }

        return next;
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
            (write, writes) = await ExecuteBatchAsync(target, writes, write, cancellationToken)
                .ConfigureAwait(false);
        } while (write.Exists);
    }

    /// <summary>
    /// Sends one batch asynchronously, the guard phase or the rest of the flush, and verifies it. The
    /// cursor goes in and out by value, because an async method cannot take it by reference.
    /// </summary>
    /// <returns>The first write of the next batch, or <c>default</c> when none is left, and the cursor after it.</returns>
    private async ValueTask<(PendingWrite Next, TWrites Writes)> ExecuteBatchAsync(
        IWriteTarget target,
        TWrites writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        var batch = target.Connection.CreateBatch();

        await using (batch.ConfigureAwait(false))
        {
            var checks = Fill(
                batch,
                target.Binder,
                ref writes,
                first,
                _readsVersions,
                out var next
            );

            try
            {
                await target
                    .Connection.OpenForAsync(batch, cancellationToken)
                    .ConfigureAwait(false);

                target.BeforeSend();
                target.Connection.BeginStatement(batch);

                try
                {
                    if (checks.ReadsVersions)
                    {
                        await ReadBatchVersionsAsync(batch, checks, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else
                    {
                        await batch.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }

                    checks.CaptureAffected(batch);
                    target.Connection.EndStatement(batch);
                }
                catch (Exception failure) when (target.Connection.FailStatement(batch, failure))
                {
                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                    throw;
                }

                VerifyAndRelease(ref checks);
            }
            finally
            {
                checks.Release();
            }

            return (next, writes);
        }
    }
}
