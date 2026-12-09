using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// <see cref="FlushMode.Auto"/> outside the user's transaction, for a stream (ADR-0006,
/// Decision 9). A stream cannot be wrapped in the implicit transaction without holding it open
/// across the enumeration, so with pending changes it refuses to run, before any I/O; without them
/// it streams in autocommit.
/// </summary>
/// <remarks>
/// Known limit: the check is <see cref="IFlushTarget.HasPendingWrites"/>, which does not see a
/// change that only collection membership holds (a new child in a <c>Persist</c> collection of a
/// loaded owner, an orphan under <c>DeleteOrphans</c>), so a stream may start with such a change
/// unflushed. ADR-0025's pure inspection is now available to detect these changes without
/// running the mutating cascade pass; adopting it here is a follow-up, not an Auto-flush change.
/// A version-only guard of an owner whose collection changed (ADR-0024) is seen by
/// <see cref="IFlushTarget.HasPendingWrites"/> only after a cascade pass marked it due, for instance a
/// failed flush that left it so: whether a stream is refused for it depends on that history.
/// </remarks>
internal sealed class RejectPendingThenExecute : QueryExecution
{
    private RejectPendingThenExecute() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static RejectPendingThenExecute Instance { get; } = new();

    public override bool BeforeStatement(IFlushTarget target)
    {
        ThrowIfPending(target);

        return false;
    }

    public override ValueTask<bool> BeforeStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    )
    {
        ThrowIfPending(target);

        return ValueTask.FromResult(false);
    }

    private static void ThrowIfPending(IFlushTarget target)
    {
        target.VerifyStreamOwnership();

        if (target.HasPendingWrites())
        {
            throw new InvalidOperationException(
                "The session has pending changes and no transaction: call Flush() or open a transaction before streaming."
            );
        }
    }
}
