using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Every write in one batch, in a transaction: the user's, or the implicit one it begins first. The
/// path for a driver whose batch is not all-or-nothing on its own (<c>BEGIN</c>, the batch,
/// <c>COMMIT</c>: three round trips whatever the number of writes), and for any batch inside the
/// user's transaction, which it joins. A failure is the session's to settle, as for
/// <see cref="StatementsInTransaction"/>.
/// </summary>
internal sealed class BatchInTransaction : WriteExecution
{
    private readonly bool _readsVersions;

    private BatchInTransaction(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static BatchInTransaction Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the versions the writes return (ADR-0016).</summary>
    private static BatchInTransaction Reading { get; } = new(readsVersions: true);

    public override WriteExecution ReadingVersions => Reading;

    public override void Execute(
        IWriteTarget target,
        ref PendingWriteCursor writes,
        in PendingWrite first
    )
    {
        target.ImplicitTransaction.EnsureStarted();

        using var batch = target.Connection.CreateBatch();

        var checks = Fill(batch, target.Binder, ref writes, first, _readsVersions);

        try
        {
            target.Connection.OpenFor(batch);

            if (checks.ReadsVersions)
            {
                ReadBatchVersions(batch, in checks);
            }
            else
            {
                batch.ExecuteNonQuery();
            }

            checks.CaptureAffected(batch);
            VerifyAndRelease(ref checks);
        }
        finally
        {
            checks.Release();
        }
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

        var batch = target.Connection.CreateBatch();

        await using (batch.ConfigureAwait(false))
        {
            var checks = Fill(batch, target.Binder, ref writes, first, _readsVersions);

            try
            {
                await target
                    .Connection.OpenForAsync(batch, cancellationToken)
                    .ConfigureAwait(false);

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
                VerifyAndRelease(ref checks);
            }
            finally
            {
                checks.Release();
            }
        }
    }
}
