using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The flush's only write, as one command in autocommit, where a single statement is atomic on its
/// own: no transaction, one round trip. A failure is settled by <see cref="AutocommitOutcome"/>,
/// knowing whether the statement was sent: a failure before that (the connection did not open, the
/// command could not be prepared, the caller cancelled before it was sent) applied nothing. The
/// command is disposed best-effort once the outcome is decided.
/// </summary>
internal sealed class AutocommitStatement<TWrites> : WriteExecution<TWrites>
    where TWrites : struct, IPendingWrites
{
    private readonly bool _readsVersions;

    private AutocommitStatement(bool readsVersions)
    {
        _readsVersions = readsVersions;
    }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static AutocommitStatement<TWrites> Instance { get; } = new(readsVersions: false);

    /// <summary>Gets the shared, stateless instance that also reads the version a write returns (ADR-0016).</summary>
    private static AutocommitStatement<TWrites> Reading { get; } = new(readsVersions: true);

    public override WriteExecution<TWrites> ReadingVersions => Reading;

    public override void Execute(IWriteTarget target, ref TWrites writes, in PendingWrite first)
    {
        var command = target.Connection.CreateCommand();
        var returnsVersion = _readsVersions && first.Source.ReturnsVersion(first.Kind);
        var sent = false;
        var affected = 0;
        var returned = default(ReturnedVersion);

        try
        {
            RequireNoRowsToRead(first);
            Prepare(command, first, target.Binder);
            target.Connection.OpenFor(command);
            sent = true;
            target.BeforeSend();
            target.Connection.BeginStatement(command);

            try
            {
                if (returnsVersion)
                {
                    returned = ReturnedVersion.ReadFrom(command);
                    affected = returned.Affected;
                }
                else
                {
                    affected = command.ExecuteNonQuery();
                }

                target.Connection.EndStatement(affected);
            }
            catch (Exception failure) when (target.Connection.FailStatement(command, failure))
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
            DisposeQuietly(command);
        }

        // Outside the try: a stale write is a known outcome (nothing was written), not a failure that
        // leaves the outcome unknown, so it must not discard the session (ADR-0010, Decision 4).
        first.Source.VerifyAffected(first, affected);

        if (returnsVersion)
        {
            VerifyReturnedOrDiscard(target, first, returned);
        }
    }

    public override async ValueTask ExecuteAsync(
        IWriteTarget target,
        TWrites writes,
        PendingWrite first,
        CancellationToken cancellationToken
    )
    {
        var command = target.Connection.CreateCommand();
        var returnsVersion = _readsVersions && first.Source.ReturnsVersion(first.Kind);
        var sent = false;
        var affected = 0;
        var returned = default(ReturnedVersion);

        try
        {
            RequireNoRowsToRead(first);
            Prepare(command, first, target.Binder);
            await target.Connection.OpenForAsync(command, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            sent = true;
            target.BeforeSend();
            target.Connection.BeginStatement(command);

            try
            {
                if (returnsVersion)
                {
                    returned = await ReturnedVersion
                        .ReadFromAsync(command, cancellationToken)
                        .ConfigureAwait(false);

                    affected = returned.Affected;
                }
                else
                {
                    affected = await command
                        .ExecuteNonQueryAsync(cancellationToken)
                        .ConfigureAwait(false);
                }

                target.Connection.EndStatement(affected);
            }
            catch (Exception failure) when (target.Connection.FailStatement(command, failure))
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
            await DisposeQuietlyAsync(command).ConfigureAwait(false);
        }

        first.Source.VerifyAffected(first, affected);

        if (returnsVersion)
        {
            VerifyReturnedOrDiscard(target, first, returned);
        }
    }

    // Its rows are checked after they are read, which only a transaction can take back.
    private static void RequireNoRowsToRead(in PendingWrite write)
    {
        if (write.Source is IReturnedRowsReader)
        {
            throw new InvalidOperationException(
                "A write whose returned rows are checked cannot run in autocommit."
            );
        }
    }

    /// <summary>
    /// A write that applied and returned no version (ADR-0016, Decision 4), or whose returned
    /// version failed conversion (ADR-0030, Decision 5), has committed already, so leaving it pending
    /// would let the next flush send it again: <see cref="AutocommitOutcome.FailAppliedVersion"/>
    /// discards the session and wraps converter failures. A stale write has thrown before this and
    /// never reaches it.
    /// </summary>
    private static void VerifyReturnedOrDiscard(
        IWriteTarget target,
        in PendingWrite write,
        in ReturnedVersion outcome
    )
    {
        try
        {
            write.Source.VerifyReturnedVersion(
                write,
                outcome.Affected,
                outcome.Returned,
                outcome.Version
            );
        }
        catch (Exception failure)
        {
            target.Autocommit.FailAppliedVersion(failure, outcome.Returned);

            throw;
        }
    }
}
