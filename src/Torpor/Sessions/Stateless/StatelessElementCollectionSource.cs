using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Transactions;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>Stateless fetch source for element collection bags (ADR-0036, ADR-0033 Decision 5).</summary>
internal sealed class StatelessElementCollectionSource(
    SessionConnection connection,
    IUserTransactionSource transactions,
    IParameterBinder binder
) : IElementCollectionFetchSource
{
    public List<TElement>[] FetchElements<TElement>(
        CollectionBatchRequest request,
        ElementCollectionEdge edge,
        ITenantBinder ownerTenant
    ) =>
        ElementCollectionQuery.Fetch<TElement, CollectionBatchQuery.GuardedPrepare>(
            connection,
            transactions,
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
        ElementCollectionQuery.FetchAsync<TElement, CollectionBatchQuery.GuardedPrepare>(
            connection,
            transactions,
            binder,
            request,
            edge,
            ownerTenant,
            cancellationToken
        );
}
