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
/// <b>Staging.</b> A call outside an explicit transaction runs as <see cref="StagedRows{TResult,
/// TMaterializer}"/>, which stages the new entities and publishes them once the call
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

    private OwnedCommand _command;

    /// <summary>Takes over the command of a consumed <see cref="SqlQuery"/>.</summary>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, with its text and parameters; the query owns it.</param>
    /// <param name="rows">How the rows become entities.</param>
    public SqlEntityQuery(IQueryOrigin origin, DbCommand command, EntityRows<TEntity> rows)
    {
        _origin = origin;
        _command = new OwnedCommand(command);
        _rows = rows;
    }

    /// <summary>
    /// Gets whether a call made now stages its new entities: only outside an explicit transaction,
    /// read through the same predicate the flush policy reads (ADR-0006, Decision 9).
    /// </summary>
    private bool Stages => !_origin.InExplicitTransaction;

    public IList<TEntity> List()
    {
        var command = Start();
        var staged = Stages;

        return Run<IList<TEntity>, EntityList<TEntity>>(
            command,
            new EntityList<TEntity>(_rows.Staged(staged)),
            staged
        );
    }

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TEntity>>(cancellationToken);
        }

        var command = Take();
        var staged = Stages;

        return RunAsync<IList<TEntity>, EntityList<TEntity>>(
            command,
            new EntityList<TEntity>(_rows.Staged(staged)),
            staged,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        var command = Start();
        var staged = Stages;

        return Run<TEntity?, UniqueEntity<TEntity>>(
            command,
            new UniqueEntity<TEntity>(_rows.Staged(staged)),
            staged
        );
    }

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        var command = Take();
        var staged = Stages;

        return RunAsync<TEntity?, UniqueEntity<TEntity>>(
            command,
            new UniqueEntity<TEntity>(_rows.Staged(staged)),
            staged,
            cancellationToken
        );
    }

    private TResult Run<TResult, TMaterializer>(
        DbCommand command,
        TMaterializer materializer,
        bool staged
    )
        where TMaterializer : struct, IEntityMaterializer<TResult> =>
        staged
            ? QueryRun.Run<TResult, StagedRows<TResult, TMaterializer>>(
                _origin,
                command,
                new StagedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query
            )
            : QueryRun.Run<TResult, MaterializedRows<TResult, TMaterializer>>(
                _origin,
                command,
                new MaterializedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query
            );

    private ValueTask<TResult> RunAsync<TResult, TMaterializer>(
        DbCommand command,
        TMaterializer materializer,
        bool staged,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IEntityMaterializer<TResult> =>
        staged
            ? QueryRun.RunAsync<TResult, StagedRows<TResult, TMaterializer>>(
                _origin,
                command,
                new StagedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            )
            : QueryRun.RunAsync<TResult, MaterializedRows<TResult, TMaterializer>>(
                _origin,
                command,
                new MaterializedRows<TResult, TMaterializer>(materializer, CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            );

    /// <summary>Checks the query and takes its command for a synchronous execution.</summary>
    private DbCommand Start()
    {
        EnsureRunnable();

        return Take();
    }

    private void EnsureRunnable() => _command.EnsureExecutable(_origin);

    private DbCommand Take() => _command.Take();
}
