using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Loading;

/// <summary>What an eager element collection fetch needs of a session: read values for one or more owners.</summary>
internal interface IElementCollectionFetchSource
{
    List<TElement>[] FetchElements<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    );

    ValueTask<List<TElement>[]> FetchElementsAsync<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant,
        CancellationToken cancellationToken
    );
}
