using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// What one <see cref="FlushMode"/> does (ADR-0006, Decision 9): how a native statement is flushed
/// (<see cref="ExecutionFor"/>) and whether a commit flushes first (<see cref="BeforeCommit"/>).
/// One stateless singleton per mode, chosen when the session's mode is set, so the session, the
/// query and the transaction never branch on the mode.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader>
/// <term>Mode</term>
/// <description>Statement in the user's transaction; query or command outside one; stream outside one; commit</description>
/// </listheader>
/// <item>
/// <term><see cref="FlushMode.Auto"/></term>
/// <description><see cref="FlushThenExecute"/>; <see cref="FlushWithStatement"/>; <see cref="RejectPendingThenExecute"/>; flushes</description>
/// </item>
/// <item>
/// <term><see cref="FlushMode.Commit"/></term>
/// <description><see cref="ExecuteOnly"/> everywhere; flushes</description>
/// </item>
/// <item>
/// <term><see cref="FlushMode.Manual"/></term>
/// <description><see cref="ExecuteOnly"/> everywhere; does not flush</description>
/// </item>
/// </list>
/// </remarks>
internal abstract class FlushPolicy
{
    /// <summary>Gets the mode this policy implements.</summary>
    public abstract FlushMode Mode { get; }

    /// <summary>Picks how a native statement is flushed.</summary>
    /// <param name="kind">How the statement returns its result.</param>
    /// <param name="inTransaction">
    /// Whether the user's transaction (a <c>SessionTransaction</c>, or the application's supplied
    /// one) is active.
    /// </param>
    /// <returns>The execution, a stateless singleton.</returns>
    public abstract QueryExecution ExecutionFor(StatementKind kind, bool inTransaction);

    /// <summary>Runs before the user's transaction commits.</summary>
    /// <param name="target">The session.</param>
    public abstract void BeforeCommit(IFlushTarget target);

    /// <summary>Runs before the user's transaction commits, asynchronously.</summary>
    /// <param name="target">The session.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the session is ready to commit.</returns>
    public abstract ValueTask BeforeCommitAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>Gets the policy of a mode.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The policy, a stateless singleton.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="mode"/> is not defined.</exception>
    public static FlushPolicy For(FlushMode mode) =>
        mode switch
        {
            FlushMode.Auto => AutoFlushPolicy.Instance,
            FlushMode.Commit => CommitFlushPolicy.Instance,
            FlushMode.Manual => ManualFlushPolicy.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown flush mode."),
        };
}
