using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>What an eager collection fetch needs of a session: to read the children of one or more owners.</summary>
internal interface ICollectionFetchSource
{
    /// <summary>
    /// Selects the children of the collections a query fetches (ADR-0017, Decision 5; ADR-0033,
    /// Decision 5), inside that query's call: the request's touched owner and candidates are the
    /// fetched owners, the scalar select when there is one owner. On a tracked session, rows stage
    /// into the call's staging or track directly inside an explicit transaction; nothing is published here.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="request">The owners and the select.</param>
    /// <param name="staging">The call's staging; <see langword="null"/> inside an explicit transaction or on a stateless session.</param>
    /// <param name="mode">How a tracked fetch tracks the children (ADR-0032, Decision 3).</param>
    /// <returns>The children of each owner in the order of the request's owners.</returns>
    List<TChild>[] FetchChildren<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode
    )
        where TChild : class;

    /// <summary>Selects the fetched children asynchronously; see <see cref="FetchChildren{TChild}"/>.</summary>
    ValueTask<List<TChild>[]> FetchChildrenAsync<TChild>(
        CollectionBatchRequest request,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TChild : class;
}
