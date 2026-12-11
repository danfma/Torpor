using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The query <see cref="ISQLQuery.AddEntity{TEntity}()"/> returns (ADR-0006, Decisions 6, 8 and 9):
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
    public SqlEntityQuery(
        IQueryOrigin origin,
        DbCommand command,
        EntityRows<TEntity> rows,
        bool? readOnly
    )
    {
        _origin = origin;
        _command = new OwnedCommand(command);
        _rows = rows;
        _readOnly = readOnly;
    }

    /// <summary>
    /// Gets whether a call made now stages its new entities: only outside an explicit transaction,
    /// read through the same predicate the flush policy reads (ADR-0006, Decision 9).
    /// </summary>
    private bool Stages => EntityQueryRun.Stages(_origin);

    public IList<TEntity> List()
    {
        var command = Start();
        var staged = Stages;

        return Run<IList<TEntity>, EntityList<TEntity, EntityRows<TEntity>>>(
            command,
            new EntityList<TEntity, EntityRows<TEntity>>(RowsOf(staged)),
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

        return RunAsync<IList<TEntity>, EntityList<TEntity, EntityRows<TEntity>>>(
            command,
            new EntityList<TEntity, EntityRows<TEntity>>(RowsOf(staged)),
            staged,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        var command = Start();
        var staged = Stages;

        return Run<TEntity?, UniqueEntity<TEntity, EntityRows<TEntity>>>(
            command,
            new UniqueEntity<TEntity, EntityRows<TEntity>>(RowsOf(staged)),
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

        return RunAsync<TEntity?, UniqueEntity<TEntity, EntityRows<TEntity>>>(
            command,
            new UniqueEntity<TEntity, EntityRows<TEntity>>(RowsOf(staged)),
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
    /// The rows of one execution: staged as the call decides, and read in the query's own mode when
    /// <see cref="ISQLQuery.SetReadOnly"/> gave one, otherwise in the mode the session's
    /// <c>DefaultReadOnly</c> gives when the call runs, not when <c>AddEntity</c> made the query, as a
    /// criteria resolves its mode (ADR-0032, Decisions 1 and 3).
    /// </summary>
    private EntityRows<TEntity> RowsOf(bool staged) =>
        _rows.Staged(staged).ReadingIn(ReadMode.Explicit(_readOnly ?? _origin.DefaultReadOnly));

    private void EnsureRunnable() => _command.EnsureExecutable(_origin);

    private DbCommand Take() => _command.Take();
}
