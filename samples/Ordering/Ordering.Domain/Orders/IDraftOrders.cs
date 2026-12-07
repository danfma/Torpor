using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Ordering.Domain.Orders;

/// <summary>Reads draft orders without exposing persistence query types.</summary>
public interface IDraftOrders
{
    /// <summary>Lists a deterministic page of the requested draft orders.</summary>
    ValueTask<IList<Order>> ListAsync(
        OrderId[] ids,
        int skip,
        int take,
        CancellationToken cancellationToken = default
    );

    /// <summary>Counts the requested draft orders independently of paging.</summary>
    ValueTask<long> CountAsync(OrderId[] ids, CancellationToken cancellationToken = default);
}
