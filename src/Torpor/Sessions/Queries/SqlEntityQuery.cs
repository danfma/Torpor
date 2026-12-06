using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The query <see cref="ISQLQuery.AddEntity{TEntity}"/> returns (ADR-0006, Decisions 6, 8 and 9):
/// it owns the command it took over and runs it once, reading every row through the session's
/// tracker of <typeparamref name="TEntity"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Staging.</b> A call outside an explicit transaction runs as <see cref="StagedRows{TEntity,
/// TResult, TMaterializer}"/>, which stages the new entities and publishes them once the call
/// succeeded; inside one, the rows run as plain <see cref="MaterializedRows{TResult,
/// TMaterializer}"/> and join the identity map as they are read. The choice reads the session's
/// transaction when the result method is called, as the flush policy's does.
/// </para>
/// <para>
/// <b>Lifecycle.</b> As <see cref="SqlQuery"/>'s: the usage checks and the token check run before
/// the command is taken, a failed usability check disposes it, and a second result method finds no
/// command and throws.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal sealed class SqlEntityQuery<TEntity> : ISQLQuery<TEntity>
    where TEntity : class
{
    private readonly IQueryOrigin _origin;
    private readonly EntityRows<TEntity> _rows;

    private DbCommand? _command;

    /// <summary>Takes over the command of a consumed <see cref="SqlQuery"/>.</summary>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, with its text and parameters; the query owns it.</param>
    /// <param name="rows">How the rows become entities.</param>
    public SqlEntityQuery(IQueryOrigin origin, DbCommand command, EntityRows<TEntity> rows)
    {
        _origin = origin;
        _command = command;
        _rows = rows;
    }

    public IList<TEntity> List() =>
        Run<IList<TEntity>, EntityList<TEntity>>(Start(), new EntityList<TEntity>(_rows));

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<IList<TEntity>>(cancellationToken)
            : RunAsync<IList<TEntity>, EntityList<TEntity>>(
                Take(),
                new EntityList<TEntity>(_rows),
                cancellationToken
            );
    }

    public TEntity? UniqueResult() =>
        Run<TEntity?, UniqueEntity<TEntity>>(Start(), new UniqueEntity<TEntity>(_rows));

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<TEntity?>(cancellationToken)
            : RunAsync<TEntity?, UniqueEntity<TEntity>>(
                Take(),
                new UniqueEntity<TEntity>(_rows),
                cancellationToken
            );
    }

    /// <summary>Gets whether the session has an explicit transaction, so rows join the identity map as read.</summary>
    private bool InUserTransaction => _origin.Transactions.Current is not null;

    private TResult Run<TResult, TMaterializer>(DbCommand command, TMaterializer materializer)
        where TMaterializer : struct, IMaterializer<TResult>
    {
        var rows = new MaterializedRows<TResult, TMaterializer>(
            materializer,
            CommandBehavior.Default
        );

        return InUserTransaction
            ? QueryRun.Run<TResult, MaterializedRows<TResult, TMaterializer>>(
                _origin,
                command,
                rows,
                StatementKind.Query
            )
            : QueryRun.Run<TResult, StagedRows<TEntity, TResult, TMaterializer>>(
                _origin,
                command,
                new StagedRows<TEntity, TResult, TMaterializer>(_rows.Tracker, rows),
                StatementKind.Query
            );
    }

    private ValueTask<TResult> RunAsync<TResult, TMaterializer>(
        DbCommand command,
        TMaterializer materializer,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IMaterializer<TResult>
    {
        var rows = new MaterializedRows<TResult, TMaterializer>(
            materializer,
            CommandBehavior.Default
        );

        return InUserTransaction
            ? QueryRun.RunAsync<TResult, MaterializedRows<TResult, TMaterializer>>(
                _origin,
                command,
                rows,
                StatementKind.Query,
                cancellationToken
            )
            : QueryRun.RunAsync<TResult, StagedRows<TEntity, TResult, TMaterializer>>(
                _origin,
                command,
                new StagedRows<TEntity, TResult, TMaterializer>(_rows.Tracker, rows),
                StatementKind.Query,
                cancellationToken
            );
    }

    /// <summary>
    /// Checks, before any I/O and without taking the command, that the query can run: not spent,
    /// and its session usable. A failed usability check spends the query and disposes the command.
    /// </summary>
    private void EnsureRunnable()
    {
        if (_command is null)
        {
            throw SqlQuery.AlreadyUsed();
        }

        try
        {
            _origin.ThrowIfUnusable();
        }
        catch
        {
            TakeCommand()?.Dispose();

            throw;
        }
    }

    /// <summary>Checks the query and takes its command for a synchronous execution.</summary>
    private DbCommand Start()
    {
        EnsureRunnable();

        return Take();
    }

    private DbCommand Take() => TakeCommand() ?? throw SqlQuery.AlreadyUsed();

    private DbCommand? TakeCommand()
    {
        var command = _command;

        _command = null;

        return command;
    }
}
