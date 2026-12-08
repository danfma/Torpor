using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Sessions.Queries.Criteria;

namespace Ordering.Persistence;

public sealed partial class OrderingSession
{
    /// <summary>
    /// The orders. Its partial methods are queries the generator implements from their signatures:
    /// each parameter named after a mapped member is an equality filter, and the return type
    /// decides the result. What needs more (a set of identifiers, an order, a page) is written by
    /// hand over the generated columns, which is how this repository implements the domain's
    /// <see cref="IDraftOrders"/>.
    /// </summary>
    public sealed partial class OrderRepository : IDraftOrders
    {
        /// <summary>Lists the orders in a status.</summary>
        public partial ValueTask<IList<Order>> WithStatus(
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        /// <summary>Lists the orders of a customer in a status.</summary>
        public partial ValueTask<IList<Order>> OfCustomer(
            OrderStatus status,
            CustomerId customerId,
            CancellationToken cancellationToken = default
        );

        /// <summary>Finds the order with a number, or <see langword="null"/>.</summary>
        public partial ValueTask<Order?> FindByNumber(
            OrderNumber number,
            CancellationToken cancellationToken = default
        );

        /// <summary>Gets the order with a number; no such order is an error.</summary>
        public partial ValueTask<Order> GetByNumber(
            OrderNumber number,
            CancellationToken cancellationToken = default
        );

        /// <summary>Counts every order.</summary>
        public partial ValueTask<long> CountAll(CancellationToken cancellationToken = default);

        /// <summary>Tells whether an order is priced in a currency.</summary>
        public partial ValueTask<bool> AnyIn(
            CurrencyCode totalCurrency,
            CancellationToken cancellationToken = default
        );

        /// <summary>Lists a deterministic page from the requested draft orders.</summary>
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

        /// <summary>Counts the requested draft orders without paging or materialization.</summary>
        public ValueTask<long> CountAsync(
            OrderId[] ids,
            CancellationToken cancellationToken = default
        ) => Drafts(ids).CountAsync(cancellationToken);

        private ICriteria<Order> Drafts(OrderId[] ids) =>
            Query().Where(OrderColumns.Id.In(ids)).Where(OrderColumns.Status.Eq(OrderStatus.Draft));
    }
}
