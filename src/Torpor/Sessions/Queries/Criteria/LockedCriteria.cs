using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Locking;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The criteria of a session with a lock (ADR-0020, Decision 5): its definition holds the lock
/// node, so its select ends with the lock's clause. <c>List</c> and <c>UniqueResult</c> need the
/// user's transaction before any command and read their rows through
/// <see cref="VersionCheckedRows{TEntity}"/>, so a row whose tracked entity has another version is
/// a <see cref="StaleObjectStateException"/> that the transaction is told of. <c>Count</c> is the
/// unlocked count and is never refused.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal sealed class LockedCriteria<TEntity>(
    CriteriaCommands<TEntity> commands,
    CriteriaDefinition<TEntity> definition
) : ICriteria<TEntity>
    where TEntity : class
{
    /// <summary>Gets what a lock asks of the session's user transaction.</summary>
    private LockTransactionRule Rule => new(commands.Origin.Transactions);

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
            ? Bind(definition.Lock(rowLock))
            : new SessionCriteria<TEntity>(commands, definition.Lock(null));

    public ICriteria<TEntity> SetReadOnly(bool readOnly) => Bind(definition.SetReadOnly(readOnly));

    public IProjectedCriteria<TRow> SetProjection<TRow>(Projection<TEntity, TRow> projection) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projection);

    public IProjectionListCriteria SetProjection(ProjectionList<TEntity> projections) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projections);

    public IList<TEntity> List()
    {
        EnsureLockable();

        var execution = commands.ExecutionOf(definition);

        try
        {
            return FetchingQueryRun.Run<
                TEntity,
                IList<TEntity>,
                EntityList<TEntity, VersionCheckedRows<TEntity>>
            >(
                commands.Origin,
                commands.Prepare(definition, definition.Select),
                new(new(commands.Tracker, execution.Mode)),
                execution.Fetches
            );
        }
        catch (StaleObjectStateException)
        {
            Rule.FailTransaction();

            throw;
        }
    }

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureLockable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TEntity>>(cancellationToken);
        }

        var execution = commands.ExecutionOf(definition);

        return ToldOfStaleRows(
            FetchingQueryRun.RunAsync<
                TEntity,
                IList<TEntity>,
                EntityList<TEntity, VersionCheckedRows<TEntity>>
            >(
                commands.Origin,
                commands.Prepare(definition, definition.Select),
                new(new(commands.Tracker, execution.Mode)),
                execution.Fetches,
                cancellationToken
            )
        );
    }

    public TEntity? UniqueResult()
    {
        EnsureLockable();

        var execution = commands.ExecutionOf(definition);

        try
        {
            return FetchingQueryRun.Run<
                TEntity,
                TEntity?,
                UniqueEntity<TEntity, VersionCheckedRows<TEntity>>
            >(
                commands.Origin,
                commands.Prepare(definition, definition.Select),
                new(new(commands.Tracker, execution.Mode)),
                execution.Fetches
            );
        }
        catch (StaleObjectStateException)
        {
            Rule.FailTransaction();

            throw;
        }
    }

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureLockable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        var execution = commands.ExecutionOf(definition);

        return ToldOfStaleRows(
            FetchingQueryRun.RunAsync<
                TEntity,
                TEntity?,
                UniqueEntity<TEntity, VersionCheckedRows<TEntity>>
            >(
                commands.Origin,
                commands.Prepare(definition, definition.Select),
                new(new(commands.Tracker, execution.Mode)),
                execution.Fetches,
                cancellationToken
            )
        );
    }

    public long Count() => commands.Count(definition);

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default) =>
        commands.CountAsync(definition, cancellationToken);

    private LockedCriteria<TEntity> Bind(CriteriaDefinition<TEntity> next) => new(commands, next);

    /// <summary>
    /// The checks before a locked statement, in the order of every locking call (ADR-0020,
    /// Decision 2): the session can run a statement, and it has the user's transaction.
    /// </summary>
    private void EnsureLockable()
    {
        commands.EnsureRunnable();
        Rule.RequireTransaction();
    }

    /// <summary>Awaits a locked execution, telling the user's transaction when a returned row was stale.</summary>
    private async ValueTask<TResult> ToldOfStaleRows<TResult>(ValueTask<TResult> execution)
    {
        try
        {
            return await execution.ConfigureAwait(false);
        }
        catch (StaleObjectStateException)
        {
            Rule.FailTransaction();

            throw;
        }
    }
}
