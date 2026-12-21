using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Transactions;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Prepares and runs single-owner and array-keyed element collection selects (ADR-0036) without
/// entity tracking, identity-map admission, or staging.
/// </summary>
internal static class ElementCollectionQuery
{
    public static DbCommand PrepareSingle<TGuard>(
        SessionConnection connection,
        IParameterBinder binder,
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ITenantBinder tenant
    )
        where TGuard : struct, CollectionBatchQuery.IPrepareGuard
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
            TGuard.Exit(connection);
        }
    }

    public static (DbCommand Command, KeyBatch Keys) PrepareBatch<TGuard>(
        SessionConnection connection,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ITenantBinder tenant
    )
        where TGuard : struct, CollectionBatchQuery.IPrepareGuard
    {
        var collector = new KeyCollector(
            binder,
            request.ForeignKey.Count,
            request.AllowDatabaseTypes
        );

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
            TGuard.Exit(connection);
        }
    }

    public static List<TElement>[] Fetch<TElement, TGuard>(
        SessionConnection connection,
        IUserTransactionSource transactions,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder tenant
    )
        where TGuard : struct, CollectionBatchQuery.IPrepareGuard
    {
        var rowReader = edge.AsRowReader<TElement>();

        if (!request.UsesArray)
        {
            var command = PrepareSingle<TGuard>(
                connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant
            );

            var values = new QueryCommand(connection, command, transactions).Read<
                List<TElement>,
                ElementList<TElement>
            >(new(rowReader), CommandBehavior.Default);

            return [values];
        }

        var progress = new ExecutionProgress();
        var (batchCommand, keys) = PrepareBatch<TGuard>(connection, binder, request, tenant);

        try
        {
            return new QueryCommand(connection, batchCommand, transactions).Read<
                List<TElement>[],
                GroupedElementList<TElement>
            >(new(rowReader, keys, request.ForeignKey, progress), CommandBehavior.Default);
        }
        catch (Exception failure) when (IsArrayBinding(failure, progress))
        {
            throw ArrayNotBound(failure);
        }
    }

    public static async ValueTask<List<TElement>[]> FetchAsync<TElement, TGuard>(
        SessionConnection connection,
        IUserTransactionSource transactions,
        IParameterBinder binder,
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder tenant,
        CancellationToken cancellationToken
    )
        where TGuard : struct, CollectionBatchQuery.IPrepareGuard
    {
        cancellationToken.ThrowIfCancellationRequested();

        var rowReader = edge.AsRowReader<TElement>();

        if (!request.UsesArray)
        {
            var command = PrepareSingle<TGuard>(
                connection,
                binder,
                request.CommandText,
                request.OwnerKey,
                request.Touched,
                tenant
            );

            var values = await new QueryCommand(connection, command, transactions)
                .ReadAsync<List<TElement>, ElementList<TElement>>(
                    new(rowReader),
                    CommandBehavior.Default,
                    cancellationToken
                )
                .ConfigureAwait(false);

            return [values];
        }

        var progress = new ExecutionProgress();
        var (batchCommand, keys) = PrepareBatch<TGuard>(connection, binder, request, tenant);

        try
        {
            return await new QueryCommand(connection, batchCommand, transactions)
                .ReadAsync<List<TElement>[], GroupedElementList<TElement>>(
                    new(rowReader, keys, request.ForeignKey, progress),
                    CommandBehavior.Default,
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

    internal static bool IsArrayBinding(Exception failure, ExecutionProgress progress) =>
        !progress.Reading && failure is InvalidCastException or NotSupportedException;

    internal static InvalidOperationException ArrayNotBound(Exception failure) =>
        new(
            "Binding the keys of an element collection batch or fetch load as one array parameter failed: the data source must bind array parameters; see the database provider's documentation.",
            failure
        );

    internal struct ElementList<TElement>(IElementRowReader<TElement> rowReader)
        : IMaterializer<List<TElement>>
    {
        private readonly List<TElement> _values = [];
        private int[] _ordinals = [];

        public List<TElement> Result => _values;

        public void Begin(DbDataReader reader) =>
            _ordinals = ResolveOrdinals(reader, rowReader.ElementColumns);

        public bool Take(DbDataReader reader)
        {
            _values.Add(rowReader.ReadElement(reader, _ordinals));

            return true;
        }
    }

    internal struct GroupedElementList<TElement> : IMaterializer<List<TElement>[]>
    {
        private readonly IElementRowReader<TElement> _rowReader;
        private readonly List<TElement>[] _groups;
        private readonly KeyBatch _keys;
        private readonly KeyColumns _foreignKey;
        private readonly ExecutionProgress _progress;

        private int[] _ordinals = [];

        public GroupedElementList(
            IElementRowReader<TElement> rowReader,
            KeyBatch keys,
            KeyColumns foreignKey,
            ExecutionProgress progress
        )
        {
            _rowReader = rowReader;
            _keys = keys;
            _foreignKey = foreignKey;
            _progress = progress;
            _groups = new List<TElement>[keys.Count];

            for (var i = 0; i < _groups.Length; i++)
            {
                _groups[i] = [];
            }
        }

        public List<TElement>[] Result => _groups;

        public void Begin(DbDataReader reader)
        {
            _progress.Reading = true;
            _ordinals = ResolveOrdinals(reader, _rowReader.ElementColumns);
            _keys.ReadKeysFrom(reader, _foreignKey);
        }

        public bool Take(DbDataReader reader)
        {
            _groups[_keys.SlotOf(reader)].Add(_rowReader.ReadElement(reader, _ordinals));

            return true;
        }
    }

    private static int[] ResolveOrdinals(
        DbDataReader reader,
        IReadOnlyList<ColumnDefinition> columns
    )
    {
        var ordinals = new int[columns.Count];

        for (var i = 0; i < columns.Count; i++)
        {
            ordinals[i] = reader.GetOrdinal(columns[i].Name);
        }

        return ordinals;
    }
}
