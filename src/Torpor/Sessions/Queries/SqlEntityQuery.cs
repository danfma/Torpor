using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The query <see cref="ISQLQuery.AddEntity{TEntity}()"/> returns (ADR-0006, Decisions 6, 8 and 9;
/// ADR-0033, Decision 5): it owns the command it took over and runs it once, reading every row
/// through <typeparamref name="TRows"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Staging.</b> A tracked call outside an explicit transaction runs as <see cref="StagedRows{TResult,
/// TMaterializer}"/>, which stages the new entities and publishes them once the call
/// succeeded; inside one, or on a stateless session, the rows run as plain <see cref="MaterializedRows{TResult,
/// TMaterializer}"/>.
/// </para>
/// <para>
/// <b>Lifecycle.</b> As <see cref="SqlQuery"/>'s: the usage checks and the token check run before
/// the command is taken, a failed usability check disposes it, and a second result method finds no
/// command and throws.
/// </para>
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TRows">How rows become entities: tracked or untracked.</typeparam>
internal sealed class SqlEntityQuery<TEntity, TRows> : ISQLQuery<TEntity>
    where TEntity : class
    where TRows : struct, ISqlEntityRows<TEntity>
{
    private readonly IQueryOrigin _origin;
    private readonly TRows _rows;
    private readonly bool? _readOnly;

    private OwnedCommand _command;

    /// <summary>Takes over the command of a consumed <see cref="SqlQuery"/>.</summary>
    /// <param name="origin">The session that prepared the command.</param>
    /// <param name="command">The command, with its text and parameters; the query owns it.</param>
    /// <param name="rows">How the rows become entities.</param>
    /// <param name="readOnly">
    /// The mode <see cref="ISQLQuery.SetReadOnly"/> gave; <see langword="null"/> for the session's
    /// <c>DefaultReadOnly</c> mode, resolved when the query runs (ADR-0032, Decision 1).
    /// </param>
    public SqlEntityQuery(IQueryOrigin origin, DbCommand command, TRows rows, bool? readOnly)
    {
        _origin = origin;
        _command = new OwnedCommand(command);
        _rows = rows;
        _readOnly = readOnly;
    }

    /// <summary>
    /// Gets whether a call made now stages its new entities: only a tracked session outside an
    /// explicit transaction (ADR-0006, Decision 9).
    /// </summary>
    private bool Stages => EntityQueryRun.Stages(_origin);

    public IList<TEntity> List()
    {
        var command = Start();
        var staged = Stages;

        return Run<IList<TEntity>, EntityList<TEntity, TRows>>(
            command,
            new EntityList<TEntity, TRows>(RowsOf(staged)),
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

        return RunAsync<IList<TEntity>, EntityList<TEntity, TRows>>(
            command,
            new EntityList<TEntity, TRows>(RowsOf(staged)),
            staged,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        var command = Start();
        var staged = Stages;

        return Run<TEntity?, UniqueEntity<TEntity, TRows>>(
            command,
            new UniqueEntity<TEntity, TRows>(RowsOf(staged)),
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

        return RunAsync<TEntity?, UniqueEntity<TEntity, TRows>>(
            command,
            new UniqueEntity<TEntity, TRows>(RowsOf(staged)),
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
        EntityQueryRun.Run<TResult, TMaterializer>(_origin, command, materializer, staged);

    private ValueTask<TResult> RunAsync<TResult, TMaterializer>(
        DbCommand command,
        TMaterializer materializer,
        bool staged,
        CancellationToken cancellationToken
    )
        where TMaterializer : struct, IEntityMaterializer<TResult> =>
        EntityQueryRun.RunAsync<TResult, TMaterializer>(
            _origin,
            command,
            materializer,
            staged,
            cancellationToken
        );

    /// <summary>Checks the query and takes its command for a synchronous execution.</summary>
    private DbCommand Start()
    {
        EnsureRunnable();

        return Take();
    }

    /// <summary>
    /// The rows of one execution: prepared with staging and any explicit read mode resolved when
    /// the call runs, not when <c>AddEntity</c> made the query (ADR-0032, Decisions 1 and 3).
    /// </summary>
    private TRows RowsOf(bool staged)
    {
        var rows = _rows;

        rows.Prepare(_origin, staged, _readOnly);

        return rows;
    }

    private void EnsureRunnable() => _command.EnsureExecutable(_origin);

    private DbCommand Take() => _command.Take();
}
