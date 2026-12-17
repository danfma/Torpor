using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;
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
    /// <summary>Binds a tenant ownership parameter without interface dispatch (zero heap allocation).</summary>
    public interface ITenantBinding
    {
        void Bind(ParameterSink sink);
    }

    /// <summary>Controls whether preparation enters the statement guard around parameter binding.</summary>
    public interface IPrepareGuard
    {
        static abstract void Enter(SessionConnection connection);

        static abstract void Exit(SessionConnection connection);
    }

    /// <summary>Leaves the statement guard to the surrounding call (tracked lazy loads and fetches).</summary>
    public readonly struct UncheckedPrepare : IPrepareGuard
    {
        public static void Enter(SessionConnection connection) { }

        public static void Exit(SessionConnection connection) { }
    }

    /// <summary>Enters the statement guard around command preparation (stateless collection fetches).</summary>
    public readonly struct GuardedPrepare : IPrepareGuard
    {
        public static void Enter(SessionConnection connection) => connection.Guard.Enter();

        public static void Exit(SessionConnection connection) => connection.Guard.Exit();
    }

    /// <summary>Prepares a scalar child select for a single owner, disposing the command on failure.</summary>
    public static DbCommand PrepareSingle<TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        TTenant tenant
    )
        where TTenant : struct, ITenantBinding =>
        PrepareSingle<UncheckedPrepare, TTenant>(
            connection,
            binder,
            select,
            ownerKey,
            owner,
            tenant
        );

    /// <summary>Executes a prepared grouped read synchronously and translates array-binding failures before the first row.</summary>
    public static List<TChild>[] ExecuteGroups<TChild, TRows, TExecutor, TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows,
        TExecutor executor
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, ICollectionGroupExecutor<TChild, TRows>
        where TTenant : struct, ITenantBinding =>
        ExecuteGroups<TChild, TRows, TExecutor, UncheckedPrepare, TTenant>(
            connection,
            binder,
            request,
            tenant,
            rows,
            executor
        );

    /// <summary>Executes a prepared grouped read asynchronously and translates array-binding failures before the first row.</summary>
    public static ValueTask<List<TChild>[]> ExecuteGroupsAsync<TChild, TRows, TExecutor, TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows,
        TExecutor executor,
        CancellationToken cancellationToken
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, IAsyncCollectionGroupExecutor<TChild, TRows>
        where TTenant : struct, ITenantBinding =>
        ExecuteGroupsAsync<TChild, TRows, TExecutor, UncheckedPrepare, TTenant>(
            connection,
            binder,
            request,
            tenant,
            rows,
            executor,
            cancellationToken
        );

    /// <summary>Executes a fetch child query (scalar for one owner, array batch for several) synchronously.</summary>
    public static List<TChild>[] Fetch<TChild, TRows, TGuard, TTenant>(
        SessionConnection connection,
        IUserTransactionSource transactions,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        if (!request.UsesArray)
        {
            var command = PrepareSingle<TGuard, TTenant>(
                connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant
            );

            var children = new QueryCommand(connection, command, transactions).Read<
                List<TChild>,
                EntityRowList<TChild, TRows>
            >(new(rows), CommandBehavior.Default);

            return [children];
        }

        return ExecuteGroups<TChild, TRows, FetchGroupExecutor<TChild, TRows>, TGuard, TTenant>(
            connection,
            binder,
            request,
            tenant,
            rows,
            new FetchGroupExecutor<TChild, TRows>(connection, transactions)
        );
    }

    /// <summary>Executes a fetch child query asynchronously; see <see cref="Fetch{TChild, TRows, TGuard, TTenant}"/>.</summary>
    public static async ValueTask<List<TChild>[]> FetchAsync<TChild, TRows, TGuard, TTenant>(
        SessionConnection connection,
        IUserTransactionSource transactions,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows,
        CancellationToken cancellationToken
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!request.UsesArray)
        {
            var command = PrepareSingle<TGuard, TTenant>(
                connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant
            );

            var children = await new QueryCommand(connection, command, transactions)
                .ReadAsync<List<TChild>, EntityRowList<TChild, TRows>>(
                    new(rows),
                    CommandBehavior.Default,
                    cancellationToken
                )
                .ConfigureAwait(false);

            return [children];
        }

        return await ExecuteGroupsAsync<
            TChild,
            TRows,
            FetchGroupExecutor<TChild, TRows>,
            TGuard,
            TTenant
        >(
                connection,
                binder,
                request,
                tenant,
                rows,
                new FetchGroupExecutor<TChild, TRows>(connection, transactions),
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private static DbCommand PrepareSingle<TGuard, TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        TTenant tenant
    )
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        TGuard.Enter(connection);

        try
        {
            var command = connection.CreateCommand();

            try
            {
                command.CommandText = select;

                var sink = new ParameterSink(command.Parameters, binder);

                ownerKey.Bind(owner, sink);
                tenant.Bind(sink);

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
            TGuard.Exit(connection);
        }
    }

    private static (DbCommand Command, KeyBatch Keys) PrepareBatch<TGuard, TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant
    )
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        var collector = new KeyCollector(binder, request.ForeignKey.Count);

        TGuard.Enter(connection);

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
                tenant.Bind(new ParameterSink(command.Parameters, binder));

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
            TGuard.Exit(connection);
        }
    }

    private static List<TChild>[] ExecuteGroups<TChild, TRows, TExecutor, TGuard, TTenant>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows,
        TExecutor executor
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, ICollectionGroupExecutor<TChild, TRows>
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch<TGuard, TTenant>(connection, binder, request, tenant);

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

    private static async ValueTask<List<TChild>[]> ExecuteGroupsAsync<
        TChild,
        TRows,
        TExecutor,
        TGuard,
        TTenant
    >(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        TTenant tenant,
        TRows rows,
        TExecutor executor,
        CancellationToken cancellationToken
    )
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
        where TExecutor : struct, IAsyncCollectionGroupExecutor<TChild, TRows>
        where TGuard : struct, IPrepareGuard
        where TTenant : struct, ITenantBinding
    {
        var progress = new ExecutionProgress();
        var (command, keys) = PrepareBatch<TGuard, TTenant>(connection, binder, request, tenant);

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

    private readonly struct FetchGroupExecutor<TChild, TRows>(
        SessionConnection connection,
        IUserTransactionSource transactions
    ) : ICollectionGroupExecutor<TChild, TRows>, IAsyncCollectionGroupExecutor<TChild, TRows>
        where TChild : class
        where TRows : struct, IEntityRows<TChild>
    {
        public List<TChild>[] Execute(
            DbCommand command,
            GroupedEntityList<TChild, TRows> materializer
        ) =>
            new QueryCommand(connection, command, transactions).Read<
                List<TChild>[],
                GroupedEntityList<TChild, TRows>
            >(materializer, CommandBehavior.Default);

        public ValueTask<List<TChild>[]> ExecuteAsync(
            DbCommand command,
            GroupedEntityList<TChild, TRows> materializer,
            CancellationToken cancellationToken
        ) =>
            new QueryCommand(connection, command, transactions).ReadAsync<
                List<TChild>[],
                GroupedEntityList<TChild, TRows>
            >(materializer, CommandBehavior.Default, cancellationToken);
    }
}
