using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Orders.Reading;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Contexts;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries;

namespace Ordering.Persistence;

public sealed partial class OrderingSession
{
    /// <summary>
    /// The orders. Its partial methods are queries the generator implements from their signatures:
    /// each parameter named after a mapped member is an equality filter, and the return type
    /// decides the result. What needs more (a set of identifiers, an order) is written as a query
    /// over the mapped members or by hand over the generated columns. This repository implements
    /// the domain's <see cref="IDraftOrders"/> with queries of its own, and explicitly: its members
    /// read only drafts, which their names do not say beside the repository's own, so they are
    /// reached through the port.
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

        /// <summary>
        /// Lists the requested orders in a status, ordered by number. What a signature cannot say
        /// (a set of identifiers, an order) is written as a query over the mapped members.
        /// </summary>
        [Query(
            """
            from o in Orders
            where ids.Contains(o.Id) && o.Status == status
            orderby o.Number, o.Id descending
            select o
            """
        )]
        public partial ValueTask<IList<Order>> InStatus(
            OrderId[] ids,
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Lists a customer's orders worth at least an amount, the largest first, with what the
        /// caller asks to fetch.
        /// </summary>
        [Query(
            """
            from o in Orders
            where o.CustomerId == customer && o.Total.Amount >= minimum
            orderby o.Total.Amount descending, o.Number
            select o
            """
        )]
        public partial ValueTask<IList<Order>> LargestOfCustomer(
            CustomerId customer,
            decimal minimum,
            Association<Order> lines,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Reads what an order list shows with native SQL: the names of the table and the columns
        /// are the mapping's, written by the session's dialect, so a column renamed in the mapping
        /// changes nothing here. Nothing is tracked: the columns fill the summary's constructor
        /// parameters by name.
        /// </summary>
        [Sql(
            "SELECT {o.Number}, {o.Status}, {o.Notes}, {o.TotalAmount} FROM {Order o} WHERE {o.Id} = :id"
        )]
        public partial ValueTask<OrderSummary?> SummaryOf(
            OrderId id,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// Reads one order with native SQL: its columns and its table are the mapping's names, and
        /// the row is tracked, as any native entity query tracks it. The sample's benchmark
        /// compares it with the same statement written with literal names.
        /// </summary>
        [Sql("SELECT {o.*} FROM {Order o} WHERE {o.Id} = :id")]
        public partial ValueTask<Order?> FindNative(
            OrderId id,
            CancellationToken cancellationToken = default
        );

        /// <summary>Lists a deterministic page from the requested draft orders.</summary>
        ValueTask<IList<Order>> IDraftOrders.ListAsync(
            OrderId[] ids,
            int skip,
            int take,
            CancellationToken cancellationToken
        ) => PageOfDrafts(ids, Page.Of(skip, take), cancellationToken);

        /// <summary>
        /// The page of the requested drafts, ordered by number and identifier: a total order, so no
        /// draft is repeated or left out from one page to the next.
        /// </summary>
        [Query(
            """
            from o in Orders
            where ids.Contains(o.Id) && o.Status == OrderStatus.Draft
            orderby o.Number, o.Id descending
            select o
            """
        )]
        private partial ValueTask<IList<Order>> PageOfDrafts(
            OrderId[] ids,
            Page page,
            CancellationToken cancellationToken
        );

        /// <summary>Counts the requested draft orders, with the filter of their pages.</summary>
        [Query(
            """
            from o in Orders
            where ids.Contains(o.Id) && o.Status == OrderStatus.Draft
            select o
            """
        )]
        private partial ValueTask<long> CountOfDrafts(
            OrderId[] ids,
            CancellationToken cancellationToken
        );

        /// <summary>Counts the requested draft orders without paging or materialization.</summary>
        ValueTask<long> IDraftOrders.CountAsync(
            OrderId[] ids,
            CancellationToken cancellationToken
        ) => CountOfDrafts(ids, cancellationToken);
    }
}
