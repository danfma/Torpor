using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>
/// What a native query runs on its <see cref="QueryCommand"/> between the hooks of its
/// <see cref="Flushing.QueryExecution"/>: rows read into a materializer, or a command's affected
/// rows. Implementations are small structs used through a constrained type parameter, so the
/// query's run sequence is written once and specialized per statement, with no virtual call.
/// </summary>
/// <typeparam name="TResult">The result of the statement.</typeparam>
internal interface IQueryStatement<TResult>
{
    /// <summary>Executes the statement; the command disposes the driver command.</summary>
    /// <param name="command">The command, which owns the driver command.</param>
    /// <returns>The result.</returns>
    TResult Execute(QueryCommand command);

    /// <summary>Executes the statement asynchronously; the command disposes the driver command.</summary>
    /// <param name="command">The command, which owns the driver command.</param>
    /// <param name="cancellationToken">Cancels opening, executing and reading.</param>
    /// <returns>The result.</returns>
    ValueTask<TResult> ExecuteAsync(QueryCommand command, CancellationToken cancellationToken);

    /// <summary>
    /// Gets whether <see cref="Complete"/> does anything. A constant per statement type, so the
    /// run skips the step, and the asynchronous run its state machine, for a statement without
    /// one.
    /// </summary>
    bool CompletesOnSuccess { get; }

    /// <summary>
    /// Runs once the whole call succeeded: the statement executed, its reader closed and, when the
    /// flush began a transaction around it, that transaction committed and its writes were
    /// accepted. CPU only. Phase 5's entity results publish their staged entities here (ADR-0006,
    /// Decision 9); a scalar or a command does nothing.
    /// </summary>
    /// <param name="result">The statement's result.</param>
    void Complete(TResult result);
}
