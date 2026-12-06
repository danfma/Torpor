using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Flushing;

/// <summary>
/// How a native statement is flushed before it runs and, when the flush began a transaction around
/// it, how that transaction ends (ADR-0006, Decision 9). <see cref="FlushPolicy.ExecutionFor"/>
/// picks one per execution. Each is a stateless singleton; the session it flushes comes in as an
/// <see cref="IFlushTarget"/>.
/// </summary>
/// <remarks>
/// The hooks are non-generic, so the statement itself, generic over its result and materializer,
/// runs between them in the caller and never through a virtual generic method, which costs a
/// runtime lookup per call under Native AOT. The caller runs
/// <see cref="BeforeStatement"/>, then the statement, read in full and closed, then
/// <see cref="AfterStatement"/>; when the statement or <see cref="AfterStatement"/> fails it runs
/// <see cref="StatementFailed"/> instead and rethrows. It calls the last two only when
/// <see cref="BeforeStatement"/> returned <see langword="true"/>.
/// </remarks>
internal abstract class QueryExecution
{
    /// <summary>Runs before the statement: flushes, or refuses to run it.</summary>
    /// <param name="target">The session.</param>
    /// <returns>
    /// <see langword="true"/> when it began a transaction around the statement, which
    /// <see cref="AfterStatement"/> or <see cref="StatementFailed"/> ends.
    /// </returns>
    public abstract bool BeforeStatement(IFlushTarget target);

    /// <summary>Runs before the statement, asynchronously; see <see cref="BeforeStatement"/>.</summary>
    /// <param name="target">The session.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns><see langword="true"/> when it began a transaction around the statement.</returns>
    public abstract ValueTask<bool> BeforeStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    );

    /// <summary>Runs once the statement succeeded and its reader closed; by default nothing.</summary>
    /// <param name="target">The session.</param>
    public virtual void AfterStatement(IFlushTarget target) { }

    /// <summary>Runs once the statement succeeded, asynchronously; by default nothing.</summary>
    /// <param name="target">The session.</param>
    /// <param name="cancellationToken">Cancels the operation.</param>
    /// <returns>A task that completes when the hook ran.</returns>
    public virtual ValueTask AfterStatementAsync(
        IFlushTarget target,
        CancellationToken cancellationToken
    ) => ValueTask.CompletedTask;

    /// <summary>Runs when the statement or <see cref="AfterStatement"/> failed; by default nothing. Never throws.</summary>
    /// <param name="target">The session.</param>
    public virtual void StatementFailed(IFlushTarget target) { }

    /// <summary>Runs when the statement failed, asynchronously; by default nothing. Never throws.</summary>
    /// <param name="target">The session.</param>
    /// <returns>A task that completes when the hook ran.</returns>
    public virtual ValueTask StatementFailedAsync(IFlushTarget target) => ValueTask.CompletedTask;
}
