using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Contexts;

namespace Ordering.Persistence.Sessions;

/// <summary>
/// The Ordering session context (design spike, docs/design/session-context-spike.md): one typed
/// repository per listed aggregate root, generated over the mappings of this assembly.
/// </summary>
[Aggregate(typeof(Order))]
[Aggregate(typeof(Customer))]
public sealed partial class OrderingSession
{
    /// <summary>
    /// The order repository. The generator adds Get, Add, Delete and Query, and implements every
    /// partial method below; the rest is the user's own code.
    /// </summary>
    public sealed partial class OrderRepository : IOrderReports
    {
        /// <summary>By signature: the parameter <c>status</c> names the member Status, so it is an equality filter.</summary>
        public partial ValueTask<IList<Order>> FindByStatus(
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        /// <summary>By signature, a single optional result: the return type decides.</summary>
        public partial ValueTask<Order?> FindByNumber(
            OrderNumber number,
            CancellationToken cancellationToken = default
        );

        /// <summary>By signature, a count.</summary>
        public partial ValueTask<long> CountByStatus(
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// A C# query expression in a string, parsed by Roslyn and translated to a criteria query
        /// at compile time; <c>status</c> and <c>minimum</c> are the method parameters.
        /// </summary>
        [Query(
            "from o in Orders where o.Status == status && o.Total.Amount > minimum orderby o.PlacedAt descending select o"
        )]
        public partial ValueTask<IList<Order>> LargeOrders(
            OrderStatus status,
            decimal minimum,
            CancellationToken cancellationToken = default
        );

        /// <summary>
        /// In native SQL with mapped-name placeholders: a join, and PostgreSQL's SKIP LOCKED, which
        /// HQL cannot express. Run it inside a transaction.
        /// </summary>
        [Sql(
            "SELECT {o.*} FROM {Order o} JOIN {Customer c} ON {c.Id} = {o.CustomerId} "
                + "WHERE {c.Name} = :customerName AND {o.Status} = :status "
                + "ORDER BY {o.Number} FOR UPDATE OF o SKIP LOCKED"
        )]
        public partial ValueTask<IList<Order>> LockPendingOf(
            string customerName,
            OrderStatus status,
            CancellationToken cancellationToken = default
        );

        /// <summary>Implements the domain port <see cref="IOrderReports"/> with a generated SQL query.</summary>
        [Sql("SELECT count(*) FROM {Order} WHERE {Order.Total.Amount} >= :minimum")]
        public partial ValueTask<long> CountAtLeast(
            decimal minimum,
            CancellationToken cancellationToken = default
        );

        /// <summary>Written by hand in the same partial class, over the generated typed columns.</summary>
        public ValueTask<IList<Order>> DraftsOf(
            CustomerId customer,
            CancellationToken cancellationToken = default
        ) =>
            Query()
                .Where(OrderColumns.CustomerId.Eq(customer))
                .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
                .OrderBy(OrderColumns.Number)
                .ListAsync(cancellationToken);
    }

    /// <summary>The customer repository: a second root, with one query.</summary>
    public sealed partial class CustomerRepository
    {
        /// <summary>By signature: the member Name.</summary>
        public partial ValueTask<Customer?> FindByName(
            string name,
            CancellationToken cancellationToken = default
        );
    }
}
