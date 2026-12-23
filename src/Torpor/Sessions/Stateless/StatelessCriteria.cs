using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Locking;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The criteria of a stateless session (ADR-0033, Decision 5): reuses <see cref="CriteriaDefinition{TEntity}"/>
/// and <see cref="FetchingQueryRun"/>, reads rows untracked, fetches references and read-only
/// collections, accepts <see cref="SetReadOnly"/> as a no-op, and requires a user transaction when
/// a row lock is selected.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal sealed class StatelessCriteria<TEntity>(
    StatelessCriteriaCommands<TEntity> commands,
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

    public ICriteria<TEntity> SetLockMode(LockMode lockMode)
    {
        var rowLock = lockMode.RowLock();

        return rowLock is null && definition.RowLock is null
            ? this
            : Bind(definition.Lock(rowLock));
    }

    public ICriteria<TEntity> SetReadOnly(bool readOnly) => this;

    public IProjectedCriteria<TRow> SetProjection<TRow>(Projection<TEntity, TRow> projection) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projection);

    public IProjectionListCriteria SetProjection(ProjectionList<TEntity> projections) =>
        ProjectedCriteriaFactory.Of(commands.Projecting, definition, projections);

    public IList<TEntity> List()
    {
        EnsureExecutable();

        var fetches = commands.FetchesOf(definition);

        return FetchingQueryRun.Run<
            TEntity,
            IList<TEntity>,
            EntityList<TEntity, UntrackedOrderedRows<TEntity>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Reader)),
            fetches
        );
    }

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureExecutable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TEntity>>(cancellationToken);
        }

        if (
            !commands.TryPrepare(
                definition,
                definition.Select,
                out var command,
                out var fetches,
                out var failure
            )
        )
        {
            return ValueTask.FromException<IList<TEntity>>(failure);
        }

        return FetchingQueryRun.RunAsync<
            TEntity,
            IList<TEntity>,
            EntityList<TEntity, UntrackedOrderedRows<TEntity>>
        >(commands.Origin, command, new(new(commands.Reader)), fetches, cancellationToken);
    }

    public TEntity? UniqueResult()
    {
        EnsureExecutable();

        var fetches = commands.FetchesOf(definition);

        return FetchingQueryRun.Run<
            TEntity,
            TEntity?,
            UniqueEntity<TEntity, UntrackedOrderedRows<TEntity>>
        >(
            commands.Origin,
            commands.Prepare(definition, definition.Select),
            new(new(commands.Reader)),
            fetches
        );
    }

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureExecutable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (
            !commands.TryPrepare(
                definition,
                definition.Select,
                out var command,
                out var fetches,
                out var failure
            )
        )
        {
            return ValueTask.FromException<TEntity?>(failure);
        }

        return FetchingQueryRun.RunAsync<
            TEntity,
            TEntity?,
            UniqueEntity<TEntity, UntrackedOrderedRows<TEntity>>
        >(commands.Origin, command, new(new(commands.Reader)), fetches, cancellationToken);
    }

    public long Count() => commands.Count(definition);

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default) =>
        commands.CountAsync(definition, cancellationToken);

    private StatelessCriteria<TEntity> Bind(CriteriaDefinition<TEntity> next) =>
        new(commands, next);

    private void EnsureExecutable()
    {
        commands.EnsureRunnable();

        if (definition.RowLock is not null)
        {
            new LockTransactionRule(commands.Origin.Transactions).RequireTransaction();
        }
    }
}
