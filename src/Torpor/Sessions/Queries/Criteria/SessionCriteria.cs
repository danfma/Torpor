using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

internal sealed class SessionCriteria<TEntity>(
    IQueryOrigin origin,
    EntityTracker<TEntity> tracker,
    ISqlDialect dialect,
    IParameterBinder binder,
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
        association.Validate(definition.Shape, tracker.Loaders.Associations);

        return Bind(definition.Fetch(association));
    }

    public IList<TEntity> List()
    {
        EnsureRunnable();

        if (definition.Fetches.Length > 0)
        {
            return QueryRun.Run<
                IList<TEntity>,
                FetchingEntityQuery<
                    TEntity,
                    IList<TEntity>,
                    EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
                >
            >(origin, Prepare(definition.Select), FetchingList(), StatementKind.Query);
        }

        var staged = EntityQueryRun.Stages(origin);

        return EntityQueryRun.Run<
            IList<TEntity>,
            EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(origin, Prepare(definition.Select), new(new(tracker, default, staged)), staged);
    }

    public ValueTask<IList<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TEntity>>(cancellationToken);
        }

        if (definition.Fetches.Length > 0)
        {
            return QueryRun.RunAsync<
                IList<TEntity>,
                FetchingEntityQuery<
                    TEntity,
                    IList<TEntity>,
                    EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
                >
            >(
                origin,
                Prepare(definition.Select),
                FetchingList(),
                StatementKind.Query,
                cancellationToken
            );
        }

        var staged = EntityQueryRun.Stages(origin);

        return EntityQueryRun.RunAsync<
            IList<TEntity>,
            EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            origin,
            Prepare(definition.Select),
            new(new(tracker, default, staged)),
            staged,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        EnsureRunnable();

        if (definition.Fetches.Length > 0)
        {
            return QueryRun.Run<
                TEntity?,
                FetchingEntityQuery<
                    TEntity,
                    TEntity?,
                    UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
                >
            >(origin, Prepare(definition.Select), FetchingUnique(), StatementKind.Query);
        }

        var staged = EntityQueryRun.Stages(origin);

        return EntityQueryRun.Run<
            TEntity?,
            UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(origin, Prepare(definition.Select), new(new(tracker, default, staged)), staged);
    }

    public ValueTask<TEntity?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TEntity?>(cancellationToken);
        }

        if (definition.Fetches.Length > 0)
        {
            return QueryRun.RunAsync<
                TEntity?,
                FetchingEntityQuery<
                    TEntity,
                    TEntity?,
                    UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
                >
            >(
                origin,
                Prepare(definition.Select),
                FetchingUnique(),
                StatementKind.Query,
                cancellationToken
            );
        }

        var staged = EntityQueryRun.Stages(origin);

        return EntityQueryRun.RunAsync<
            TEntity?,
            UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
        >(
            origin,
            Prepare(definition.Select),
            new(new(tracker, default, staged)),
            staged,
            cancellationToken
        );
    }

    public long Count()
    {
        EnsureRunnable();

        return QueryRun.Run<long, MaterializedRows<long, CountRows>>(
            origin,
            Prepare(definition.Count),
            new(new(), CommandBehavior.Default),
            StatementKind.Query
        );
    }

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default)
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<long>(cancellationToken);
        }

        return QueryRun.RunAsync<long, MaterializedRows<long, CountRows>>(
            origin,
            Prepare(definition.Count),
            new(new(), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    private SessionCriteria<TEntity> Bind(CriteriaDefinition<TEntity> next) =>
        new(origin, tracker, dialect, binder, next);

    /// <summary>The statement of a listing call with fetches (ADR-0017, Decision 5).</summary>
    private FetchingEntityQuery<
        TEntity,
        IList<TEntity>,
        EntityList<TEntity, EntityRows<TEntity, OrderedColumns>>
    > FetchingList()
    {
        var staging = StagingOfCall();

        return new(new(RowsOf(staging)), staging, FetchesOfCall());
    }

    /// <summary>The statement of a unique-result call with fetches (ADR-0017, Decision 5).</summary>
    private FetchingEntityQuery<
        TEntity,
        TEntity?,
        UniqueEntity<TEntity, EntityRows<TEntity, OrderedColumns>>
    > FetchingUnique()
    {
        var staging = StagingOfCall();

        return new(new(RowsOf(staging)), staging, FetchesOfCall());
    }

    private EntityRows<TEntity, OrderedColumns> RowsOf(CallStaging? staging) =>
        new(tracker, default, staging is not null);

    /// <summary>A call outside an explicit transaction stages across trackers (ADR-0017, Decision 8).</summary>
    private CallStaging? StagingOfCall() =>
        EntityQueryRun.Stages(origin) ? new CallStaging() : null;

    /// <summary>The fetches of one call, in call order, each with its own state.</summary>
    private CollectionFetch[] FetchesOfCall()
    {
        var fetches = new CollectionFetch[definition.Fetches.Length];

        for (var i = 0; i < fetches.Length; i++)
        {
            fetches[i] = definition
                .Fetches[i]
                .Accept(new AssociationFetch<TEntity>(tracker.Loaders));
        }

        return fetches;
    }

    private void EnsureRunnable()
    {
        origin.ThrowIfUnusable();
        origin.Connection.Guard.ThrowIfReading();
    }

    private DbCommand Prepare(CriteriaCommandShape shape)
    {
        origin.Connection.Guard.Enter();

        try
        {
            var command = origin.Connection.CreateCommand();

            try
            {
                command.CommandText = definition.Render(
                    new(
                        dialect,
                        binder.Placeholders,
                        definition.Shape.IsTenantScoped ? definition.Shape : null
                    ),
                    shape
                );

                var sink = new ParameterSink(command.Parameters, binder);

                definition.BindPredicate(sink);
                tracker.BindTenant(sink);
                shape.Bind(sink);

                return command;
            }
            catch
            {
                command.Dispose();

                throw;
            }
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }
}
