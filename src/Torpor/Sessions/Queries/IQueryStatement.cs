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
}
