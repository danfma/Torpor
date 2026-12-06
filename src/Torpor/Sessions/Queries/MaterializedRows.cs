using System.Data;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>A query whose rows are read into a materializer, inside the I/O boundary of <see cref="QueryCommand"/>.</summary>
/// <typeparam name="TResult">The result of the materializer.</typeparam>
/// <typeparam name="TMaterializer">The materializer of the result's cardinality.</typeparam>
internal readonly struct MaterializedRows<TResult, TMaterializer> : IQueryStatement<TResult>
    where TMaterializer : struct, IMaterializer<TResult>
{
    private readonly TMaterializer _materializer;
    private readonly CommandBehavior _behavior;

    /// <summary>Creates the statement.</summary>
    /// <param name="materializer">The materializer; each execution works on its own copy.</param>
    /// <param name="behavior">The behaviour of the reader.</param>
    public MaterializedRows(TMaterializer materializer, CommandBehavior behavior)
    {
        _materializer = materializer;
        _behavior = behavior;
    }

    public TResult Execute(QueryCommand command) =>
        command.Read<TResult, TMaterializer>(_materializer, _behavior);

    public ValueTask<TResult> ExecuteAsync(
        QueryCommand command,
        CancellationToken cancellationToken
    ) => command.ReadAsync<TResult, TMaterializer>(_materializer, _behavior, cancellationToken);

    public bool CompletesOnSuccess => false;

    public void Complete(TResult result) { }
}
