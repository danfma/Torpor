using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Loading;

/// <summary>What a lazy element collection loader needs of its session without extending <see cref="ICollectionSource"/>.</summary>
internal interface IElementCollectionSource : IElementCollectionFetchSource
{
    bool IsDisposed { get; }

    void ThrowIfCannotLoad();

    List<TElement> ReadElements<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    );

    ValueTask<List<TElement>> ReadElementsAsync<TElement>(
        string select,
        ICollectionOwnerKey ownerKey,
        object owner,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    );

    List<TElement>[] ReadElementsBatch<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    );

    ValueTask<List<TElement>[]> ReadElementsBatchAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    );
}
