using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;

namespace Ordering.Persistence.Orders;

/// <summary>Composes typed draft selections in the persistence adapter, not the application.</summary>
public sealed class DraftOrders(ISession session) : IDraftOrders
{
    /// <summary>Lists a deterministic page from the requested orders.</summary>
    public ValueTask<IList<Order>> ListAsync(
        OrderId[] ids,
        int skip,
        int take,
        CancellationToken cancellationToken = default
    ) =>
        Drafts(ids)
            .OrderBy(OrderColumns.Number)
            .OrderBy(OrderColumns.Id.Desc())
            .Skip(skip)
            .Take(take)
            .ListAsync(cancellationToken);

    /// <summary>Counts matching draft rows without paging or materialization.</summary>
    public ValueTask<long> CountAsync(
        OrderId[] ids,
        CancellationToken cancellationToken = default
    ) => Drafts(ids).CountAsync(cancellationToken);

    private ICriteria<Order> Drafts(OrderId[] ids) =>
        session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .Where(OrderColumns.Status.Eq(OrderStatus.Draft));
}
