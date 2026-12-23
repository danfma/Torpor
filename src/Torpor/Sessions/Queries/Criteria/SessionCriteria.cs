using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Locking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The criteria of a session without a lock. With a lock mode it hands its definition to
/// <see cref="LockedCriteria{TEntity}"/> (ADR-0020, Decision 5), so its own executions know nothing
/// of locks, transactions or version checks.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal sealed class SessionCriteria<TEntity>(
    CriteriaCommands<TEntity> commands,
    CriteriaDefinition<TEntity> definition
) : ICriteria<TEntity>
    where TEntity : class
{
    public ICriteria<TEntity> Where(Criterion<TEntity> criterion) =>
        Bind(definition.Where(criterion));

    public ICriteria<TEntity> OrderBy<TValue>(Column<TEntity, TValue> column)
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(column);
        return OrderBy(column.Asc());
    }

    public ICriteria<TEntity> OrderBy(Order<TEntity> order) => Bind(definition.OrderBy(order));

    public ICriteria<TEntity> Skip(int count) => Bind(definition.Skip(count));

    public ICriteria<TEntity> Take(int count) => Bind(definition.Take(count));

    public ICriteria<TEntity> Fetch(Association<TEntity> association)
    {
        ArgumentNullException.ThrowIfNull(association);
        commands.Validate(association, definition);

        return Bind(definition.Fetch(association));
    }

    public ICriteria<TEntity> SetLockMode(LockMode lockMode) =>
        lockMode.RowLock() is { } rowLock
            ? new LockedCriteria<TEntity>(commands, definition.Lock(rowLock))
            : this;

    public ICriteria<TEntity> SetReadOnly(bool readOnly) => Bind(definition.SetReadOnly(readOnly));

    public IProjectedCriteria<TRow> SetProjection<TRow>(Projection<TEntity, TRow> projection) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projection);

    public IProjectionListCriteria SetProjection(ProjectionList<TEntity> projections) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projections);

    public IList<TEntity> List()
    {
        commands.EnsureRunnable();

        var execution = commands.ExecutionOf(definition);

        return FetchingQueryRun.Run<
            TEntity,
            IList<TEntity>,
            EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Tracker, default, false, execution.Mode)),
            execution.Fetches
        );
    }

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        commands.EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TEntity>>(cancellationToken);
        }

        var execution = commands.ExecutionOf(definition);

        return FetchingQueryRun.RunAsync<
            TEntity,
            IList<TEntity>,
            EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Tracker, default, false, execution.Mode)),
            execution.Fetches,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        commands.EnsureRunnable();

        var execution = commands.ExecutionOf(definition);

        return FetchingQueryRun.Run<
            TEntity,
            TEntity?,
            UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Tracker, default, false, execution.Mode)),
            execution.Fetches
        );
    }

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        commands.EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        var execution = commands.ExecutionOf(definition);

        return FetchingQueryRun.RunAsync<
            TEntity,
            TEntity?,
            UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Tracker, default, false, execution.Mode)),
            execution.Fetches,
            cancellationToken
        );
    }

    public long Count() => commands.Count(definition);

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default) =>
        commands.CountAsync(definition, cancellationToken);

    private SessionCriteria<TEntity> Bind(CriteriaDefinition<TEntity> next) => new(commands, next);
}
