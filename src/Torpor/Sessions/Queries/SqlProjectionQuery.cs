using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The query <see cref="ISQLQuery.SetResultTransformer{TResult}"/> returns (ADR-0006, Decisions 6
/// and 7): it owns the command it took over and runs it once, reading every row through the row
/// reader its transformer created for this execution.
/// </summary>
/// <remarks>
/// <b>Lifecycle.</b> As <see cref="SqlQuery"/>'s: the usage checks (the query not spent, the
/// session usable, every member readable by the factory) and the token check run before the
/// command is taken, so they precede any flush, open or execution; a failed check disposes the
/// command, and a second result method finds none and throws. Nothing is tracked or staged: a
/// projected row is not an entity.
/// </remarks>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
internal sealed class SqlProjectionQuery<TResult> : ISQLQuery<TResult>
    where TResult : class
{
    private readonly IQueryOrigin _origin;
    private readonly RowReader<TResult> _rows;

    private OwnedCommand _command;

    /// <summary>Takes over the command of a consumed <see cref="SqlQuery"/>.</summary>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, with its text and parameters; the query owns it.</param>
    /// <param name="rows">The row reader of this query's one execution.</param>
    public SqlProjectionQuery(IQueryOrigin origin, DbCommand command, RowReader<TResult> rows)
    {
        _origin = origin;
        _command = new OwnedCommand(command);
        _rows = rows;
    }

    public IList<TResult> List() =>
        QueryRun.Run<IList<TResult>, MaterializedRows<IList<TResult>, ProjectionList<TResult>>>(
            _origin,
            Start(),
            ListRows(),
            StatementKind.Query
        );

    public ValueTask<IList<TResult>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<IList<TResult>>(cancellationToken)
            : QueryRun.RunAsync<
                IList<TResult>,
                MaterializedRows<IList<TResult>, ProjectionList<TResult>>
            >(_origin, Take(), ListRows(), StatementKind.Query, cancellationToken);
    }

    public TResult? UniqueResult() =>
        QueryRun.Run<TResult?, MaterializedRows<TResult?, UniqueProjection<TResult>>>(
            _origin,
            Start(),
            UniqueRows(),
            StatementKind.Query
        );

    public ValueTask<TResult?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<TResult?>(cancellationToken)
            : QueryRun.RunAsync<TResult?, MaterializedRows<TResult?, UniqueProjection<TResult>>>(
                _origin,
                Take(),
                UniqueRows(),
                StatementKind.Query,
                cancellationToken
            );
    }

    private MaterializedRows<IList<TResult>, ProjectionList<TResult>> ListRows() =>
        new(new ProjectionList<TResult>(_rows), CommandBehavior.Default);

    private MaterializedRows<TResult?, UniqueProjection<TResult>> UniqueRows() =>
        new(new UniqueProjection<TResult>(_rows), CommandBehavior.Default);

    /// <summary>
    /// Checks, before any I/O and without taking the command, that the query can run and that the
    /// factory can read every member of the result type. A failed check spends the query and
    /// disposes the command.
    /// </summary>
    private void EnsureRunnable()
    {
        _command.EnsureExecutable(_origin);

        try
        {
            _rows.Validate();
        }
        catch
        {
            _command.Abandon();

            throw;
        }
    }

    /// <summary>Checks the query and takes its command for a synchronous execution.</summary>
    private DbCommand Start()
    {
        EnsureRunnable();

        return Take();
    }

    private DbCommand Take() => _command.Take();
}
