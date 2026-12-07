using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;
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

    public IList<TEntity> List()
    {
        EnsureRunnable();
        var staged = EntityQueryRun.Stages(origin);
        return EntityQueryRun.Run<IList<TEntity>, OrderedEntityList<TEntity>>(
            origin,
            Prepare(false),
            new(new(tracker, default, staged)),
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

        var staged = EntityQueryRun.Stages(origin);
        return EntityQueryRun.RunAsync<IList<TEntity>, OrderedEntityList<TEntity>>(
            origin,
            Prepare(false),
            new(new(tracker, default, staged)),
            staged,
            cancellationToken
        );
    }

    public TEntity? UniqueResult()
    {
        EnsureRunnable();
        var staged = EntityQueryRun.Stages(origin);
        return EntityQueryRun.Run<TEntity?, OrderedUniqueEntity<TEntity>>(
            origin,
            Prepare(false),
            new(new(tracker, default, staged)),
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

        var staged = EntityQueryRun.Stages(origin);
        return EntityQueryRun.RunAsync<TEntity?, OrderedUniqueEntity<TEntity>>(
            origin,
            Prepare(false),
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
            Prepare(true),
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
            Prepare(true),
            new(new(), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    private SessionCriteria<TEntity> Bind(CriteriaDefinition<TEntity> next) =>
        new(origin, tracker, dialect, binder, next);

    private void EnsureRunnable()
    {
        origin.ThrowIfUnusable();
        origin.Connection.Guard.ThrowIfReading();
    }

    private DbCommand Prepare(bool count)
    {
        var command = origin.Connection.CreateCommand();
        origin.Connection.Guard.Enter();

        try
        {
            command.CommandText = definition.Render(dialect, binder.Placeholders, count);
            definition.Bind(new ParameterSink(command.Parameters, binder), count);
            return command;
        }
        catch
        {
            command.Dispose();
            throw;
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }
}

internal struct CountRows : IMaterializer<long>
{
    private long _value;
    public readonly long Result => _value;

    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _value = reader.GetInt64(0);
        return false;
    }
}
