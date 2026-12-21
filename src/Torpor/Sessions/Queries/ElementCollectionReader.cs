using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Reads scalar, converted, enum, and component element collection rows for a tracked session
/// without flushing, identity-map admission, or entity staging (ADR-0036).
/// </summary>
internal sealed class ElementCollectionReader(ITrackedQueryOrigin session, IParameterBinder binder)
{
    private readonly UnflushedOrigin _origin = new(session);

    public void ThrowIfCannotLoad()
    {
        _origin.ThrowIfUnusable();
        _origin.Connection.Guard.ThrowIfReading();
    }

    public List<TElement> ReadElements<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    )
    {
        ThrowIfCannotLoad();

        var command = ElementCollectionQuery.PrepareSingle<CollectionBatchQuery.UncheckedPrepare>(
            _origin.Connection,
            binder,
            select,
            ownerKey,
            owner,
            ownerTenant
        );

        return QueryRun.Run<
            List<TElement>,
            MaterializedRows<List<TElement>, ElementCollectionQuery.ElementList<TElement>>
        >(
            _origin,
            command,
            new(new(edge.AsRowReader<TElement>()), CommandBehavior.Default),
            StatementKind.Query
        );
    }

    public ValueTask<List<TElement>> ReadElementsAsync<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    )
    {
        ThrowIfCannotLoad();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<List<TElement>>(cancellationToken);
        }

        var command = ElementCollectionQuery.PrepareSingle<CollectionBatchQuery.UncheckedPrepare>(
            _origin.Connection,
            binder,
            select,
            ownerKey,
            owner,
            ownerTenant
        );

        return QueryRun.RunAsync<
            List<TElement>,
            MaterializedRows<List<TElement>, ElementCollectionQuery.ElementList<TElement>>
        >(
            _origin,
            command,
            new(new(edge.AsRowReader<TElement>()), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    public List<TElement>[] ReadElementsBatch<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    )
    {
        ThrowIfCannotLoad();

        var progress = new ExecutionProgress();
        var (command, keys) =
            ElementCollectionQuery.PrepareBatch<CollectionBatchQuery.UncheckedPrepare>(
                _origin.Connection,
                binder,
                request,
                ownerTenant
            );

        try
        {
            return QueryRun.Run<
                List<TElement>[],
                MaterializedRows<
                    List<TElement>[],
                    ElementCollectionQuery.GroupedElementList<TElement>
                >
            >(
                _origin,
                command,
                new(
                    new(edge.AsRowReader<TElement>(), keys, request.ForeignKey, progress),
                    CommandBehavior.Default
                ),
                StatementKind.Query
            );
        }
        catch (Exception failure) when (ElementCollectionQuery.IsArrayBinding(failure, progress))
        {
            throw ElementCollectionQuery.ArrayNotBound(failure);
        }
    }

    public async ValueTask<List<TElement>[]> ReadElementsBatchAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    )
    {
        ThrowIfCannotLoad();
        cancellationToken.ThrowIfCancellationRequested();

        var progress = new ExecutionProgress();
        var (command, keys) =
            ElementCollectionQuery.PrepareBatch<CollectionBatchQuery.UncheckedPrepare>(
                _origin.Connection,
                binder,
                request,
                ownerTenant
            );

        try
        {
            return await QueryRun
                .RunAsync<
                    List<TElement>[],
                    MaterializedRows<
                        List<TElement>[],
                        ElementCollectionQuery.GroupedElementList<TElement>
                    >
                >(
                    _origin,
                    command,
                    new(
                        new(edge.AsRowReader<TElement>(), keys, request.ForeignKey, progress),
                        CommandBehavior.Default
                    ),
                    StatementKind.Query,
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (ElementCollectionQuery.IsArrayBinding(failure, progress))
        {
            throw ElementCollectionQuery.ArrayNotBound(failure);
        }
    }

    public List<TElement>[] FetchElements<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    ) =>
        ElementCollectionQuery.Fetch<TElement, CollectionBatchQuery.UncheckedPrepare>(
            _origin.Connection,
            _origin.Transactions,
            binder,
            request,
            edge,
            ownerTenant
        );

    public ValueTask<List<TElement>[]> FetchElementsAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    ) =>
        ElementCollectionQuery.FetchAsync<TElement, CollectionBatchQuery.UncheckedPrepare>(
            _origin.Connection,
            _origin.Transactions,
            binder,
            request,
            edge,
            ownerTenant,
            cancellationToken
        );
}
