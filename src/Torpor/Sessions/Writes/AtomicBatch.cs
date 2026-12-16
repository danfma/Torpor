using System;
using System.Threading;
using System.Threading.Tasks;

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
internal sealed class AtomicBatch<TWrites> : WriteExecution<TWrites>
    where TWrites : struct, IPendingWrites
{
    private readonly bool _readsVersions;

    private AtomicBatch(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static AtomicBatch<TWrites> Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the versions the writes return (ADR-0016).</summary>
    private static AtomicBatch<TWrites> Reading { get; } = new(readsVersions: true);

    public override WriteExecution<TWrites> ReadingVersions => Reading;

    public override void Execute(IWriteTarget target, ref TWrites writes, in PendingWrite first)
    {
        var batch = target.Connection.CreateBatch();
        var sent = false;
        var checks = default(BatchWriteChecks);

        try
        {
            try
            {
                checks = Fill(
                    batch,
                    target.Binder,
                    ref writes,
                    first,
                    _readsVersions,
                    out var next
                );
                RequireNoCheckedWrite(in checks);
                RequireNoFollowingWrite(in next);

                target.Connection.OpenFor(batch);
                sent = true;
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

                    // Before the finally disposes the batch, which takes its commands' counts with it.
                    checks.CaptureAffected(batch);
                    target.Connection.EndStatement(batch);
                }
                catch (Exception failure) when (target.Connection.FailStatement(batch, failure))
                {
                    // Never entered: FailStatement only observes (ADR-0028, Decision 1).
                    throw;
                }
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

            VerifyOutcome(target, ref checks);
        }
        finally
        {
            checks.Release();
        }
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        TWrites writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        var batch = target.Connection.CreateBatch();
        var sent = false;
        var checks = default(BatchWriteChecks);

        try
        {
            try
            {
                checks = Fill(
                    batch,
                    target.Binder,
                    ref writes,
                    first,
                    _readsVersions,
                    out var next
                );
                RequireNoCheckedWrite(in checks);
                RequireNoFollowingWrite(in next);

                await target
                    .Connection.OpenForAsync(batch, cancellationToken)
                    .ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();
                sent = true;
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

            VerifyOutcome(target, ref checks);
        }
        finally
        {
            checks.Release();
        }
    }

    /// <summary>
    /// A write that applied and returned no version (ADR-0016, Decision 4), or whose returned
    /// version failed conversion (ADR-0030, Decision 5), has committed already, so
    /// <see cref="AutocommitOutcome.FailAppliedVersion"/> discards the session rather than leaving
    /// the write pending to be sent again, and wraps converter failures. Only returned-version checks
    /// can fail here, because <see cref="RequireNoCheckedWrite"/> admits no write whose rows are
    /// checked.
    /// </summary>
    private static void VerifyOutcome(IWriteTarget target, ref BatchWriteChecks checks)
    {
        try
        {
            VerifyAndRelease(ref checks);
        }
        catch (Exception failure)
        {
            target.Autocommit.FailAppliedVersion(failure);

            throw;
        }
    }

    /// <summary>
    /// A batch outside a transaction cannot undo the other writes of a stale one (0 rows is not an
    /// error), so <c>Session</c> never routes an update or a delete here (ADR-0019, Decision 6). Reaching this is a bug in the session, caught before anything is sent. A write that
    /// only returns a version (an insert) is not checked.
    /// </summary>
    private static void RequireNoCheckedWrite(in BatchWriteChecks checks)
    {
        if (checks.HasAffectedRowChecks)
        {
            throw new InvalidOperationException(
                "A write whose affected rows must be checked reached an atomic batch outside a transaction; the session must send it in the implicit transaction."
            );
        }
    }

    private static void RequireNoFollowingWrite(in PendingWrite next)
    {
        // Fill stops early only after a guard phase, and a guard is a checked write: nothing is left behind here.
        if (next.Exists)
        {
            throw new InvalidOperationException(
                "A write was left unsent by an atomic batch: only a guard phase ends a batch early, and a guard never reaches an atomic batch."
            );
        }
    }
}
