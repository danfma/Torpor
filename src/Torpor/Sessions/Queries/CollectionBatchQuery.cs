using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>Executes a batch child query over a prepared <see cref="GroupedEntityList{TEntity, TRows}"/> synchronously.</summary>
internal interface ICollectionGroupExecutor<TChild, TRows>
    where TChild : class
    where TRows : struct, IEntityRows<TChild>
{
    List<TChild>[] Execute(DbCommand command, GroupedEntityList<TChild, TRows> materializer);
}

/// <summary>Executes a batch child query over a prepared <see cref="GroupedEntityList{TEntity, TRows}"/> asynchronously.</summary>
internal interface IAsyncCollectionGroupExecutor<TChild, TRows>
    where TChild : class
    where TRows : struct, IEntityRows<TChild>
{
    ValueTask<List<TChild>[]> ExecuteAsync(
        DbCommand command,
        GroupedEntityList<TChild, TRows> materializer,
        CancellationToken cancellationToken
    );
}

/// <summary>
/// Prepares and runs single-owner and array-keyed collection child selects shared by tracked lazy
/// loads, tracked fetches, and stateless fetches: owns <see cref="KeyCollector"/> preparation,
/// <see cref="ExecutionProgress"/> tracking, and driver array-binding error translation in one place.
/// </summary>
internal static class CollectionBatchQuery
{
    /// <summary>Prepares a scalar child select for a single owner, disposing the command on failure.</summary>
    public static DbCommand PrepareSingle(
        SessionConnection connection,
        IParameterBinder binder,
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ITenantBinder tenant,
        bool guard = false
    )
    {
        if (guard)
        {
            connection.Guard.Enter();
        }

        try
        {
            var command = connection.CreateCommand();

            try
            {
                command.CommandText = select;

                var sink = new ParameterSink(command.Parameters, binder);

                ownerKey.Bind(owner, sink);
                tenant.BindTenant(sink);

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
            if (guard)
            {
                connection.Guard.Exit();
            }
        }
    }

    /// <summary>Prepares a batched child select keyed by an array of owner keys, disposing the command on failure.</summary>
    public static (DbCommand Command, KeyBatch Keys) PrepareBatch(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant,
        bool guard = false
    )
    {
        var collector = new KeyCollector(binder, request.ForeignKey.Count);

        if (guard)
        {
            connection.Guard.Enter();
        }

        try
        {
            var command = connection.CreateCommand();

            try
            {
                command.CommandText = request.CommandText;

                Collect(collector, request.OwnerKey, request.Touched);

                foreach (var candidate in request.Candidates)
                {
                    Collect(collector, request.OwnerKey, candidate);
                }

                collector.BindArray(command.Parameters);
                tenant.BindTenant(new ParameterSink(command.Parameters, binder));

                return (command, collector.Keys);
            }
            catch
            {
                command.Dispose();

                throw;
            }
        }
        finally
        {
            if (guard)
            {
                connection.Guard.Exit();
            }
        }
    }

    /// <summary>Executes a prepared grouped read synchronously and translates array-binding failures before the first row.</summary>
    public static List<TChild>[] ExecuteGroups<TChild, TRows, TExecutor>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant,
        TRows rows,
        TExecutor executor,
        bool guard = false
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, ICollectionGroupExecutor<TChild, TRows>
    {
        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch(connection, binder, request, tenant, guard);

        try
        {
            return executor.Execute(
                command,
                new GroupedEntityList<TChild, TRows>(rows, keys, request.ForeignKey, progress)
            );
        }
        catch (Exception failure) when (IsArrayBinding(failure, progress))
        {
            throw ArrayNotBound(failure);
        }
    }

    /// <summary>Executes a prepared grouped read asynchronously and translates array-binding failures before the first row.</summary>
    public static async ValueTask<List<TChild>[]> ExecuteGroupsAsync<TChild, TRows, TExecutor>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant,
        TRows rows,
        TExecutor executor,
        CancellationToken cancellationToken,
        bool guard = false
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, IAsyncCollectionGroupExecutor<TChild, TRows>
    {
        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch(connection, binder, request, tenant, guard);

        try
        {
            return await executor
                .ExecuteAsync(
                    command,
                    new GroupedEntityList<TChild, TRows>(rows, keys, request.ForeignKey, progress),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (IsArrayBinding(failure, progress))
        {
            throw ArrayNotBound(failure);
        }
    }

    /// <summary>Executes a fetch child query (scalar for one owner, array batch for several) synchronously.</summary>
    public static List<TChild>[] Fetch<TChild, TRows>(
        IQueryOrigin origin,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant,
        TRows rows,
        bool guard = false
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
    {
        if (!request.UsesArray)
        {
            var command = PrepareSingle(
                origin.Connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant,
                guard
            );

            var children = new QueryCommand(origin.Connection, command, origin.Transactions).Read<
                List<TChild>,
                EntityRowList<TChild, TRows>
            >(new(rows), CommandBehavior.Default);

            return [children];
        }

        return ExecuteGroups<TChild, TRows, FetchGroupExecutor<TChild, TRows>>(
            origin.Connection,
            binder,
            request,
            tenant,
            rows,
            new FetchGroupExecutor<TChild, TRows>(origin),
            guard
        );
    }

    /// <summary>Executes a fetch child query asynchronously; see <see cref="Fetch{TChild, TRows}"/>.</summary>
    public static async ValueTask<List<TChild>[]> FetchAsync<TChild, TRows>(
        IQueryOrigin origin,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant,
        TRows rows,
        CancellationToken cancellationToken,
        bool guard = false
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.UsesArray)
        {
            var command = PrepareSingle(
                origin.Connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant,
                guard
            );

            var children = await new QueryCommand(origin.Connection, command, origin.Transactions)
                .ReadAsync<List<TChild>, EntityRowList<TChild, TRows>>(
                    new(rows),
                    CommandBehavior.Default,
                    cancellationToken
                )
                .ConfigureAwait(false);

            return [children];
        }

        return await ExecuteGroupsAsync<TChild, TRows, FetchGroupExecutor<TChild, TRows>>(
                origin.Connection,
                binder,
                request,
                tenant,
                rows,
                new FetchGroupExecutor<TChild, TRows>(origin),
                cancellationToken,
                guard
            )
            .ConfigureAwait(false);
    }

    private static void Collect(KeyCollector collector, ICollectionOwnerKey ownerKey, object owner)
    {
        ownerKey.Bind(owner, collector.Sink());
        collector.EndKey();
    }

    /// <summary>An <see cref="InvalidCastException"/> or <see cref="NotSupportedException"/> before the first row: the driver could not write the array.</summary>
    private static bool IsArrayBinding(Exception failure, ExecutionProgress progress) =>
        !progress.Reading && failure is InvalidCastException or NotSupportedException;

    private static InvalidOperationException ArrayNotBound(Exception failure) =>
        new(
            "Binding the keys of a batch or fetch load as one array parameter failed: the data source must bind array parameters; see the database provider's documentation.",
            failure
        );

    private readonly struct FetchGroupExecutor<TChild, TRows>(IQueryOrigin origin)
        : ICollectionGroupExecutor<TChild, TRows>,
            IAsyncCollectionGroupExecutor<TChild, TRows>
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
    {
        public List<TChild>[] Execute(
            DbCommand command,
            GroupedEntityList<TChild, TRows> materializer
        ) =>
            new QueryCommand(origin.Connection, command, origin.Transactions).Read<
                List<TChild>[],
                GroupedEntityList<TChild, TRows>
            >(materializer, CommandBehavior.Default);

        public ValueTask<List<TChild>[]> ExecuteAsync(
            DbCommand command,
            GroupedEntityList<TChild, TRows> materializer,
            CancellationToken cancellationToken
        ) =>
            new QueryCommand(origin.Connection, command, origin.Transactions).ReadAsync<
                List<TChild>[],
                GroupedEntityList<TChild, TRows>
            >(materializer, CommandBehavior.Default, cancellationToken);
    }
}
