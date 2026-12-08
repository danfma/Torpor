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
[SqlFunction("upper", typeof(string), typeof(string))]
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

        /// <summary>Null coalescing, C# member style.</summary>
        [Query("from o in Orders where (o.Notes ?? fallback) == text select o")]
        public partial ValueTask<IList<Order>> NotesOrMember(
            string fallback,
            string text,
            CancellationToken cancellationToken = default
        );

        /// <summary>Null coalescing, decoupled function style.</summary>
        [Query("from o in Orders where coalesce(o.Notes, fallback) == text select o")]
        public partial ValueTask<IList<Order>> NotesOrFunction(
            string fallback,
            string text,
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
        /// <summary>Lower-casing, C# member style.</summary>
        [Query("from c in Customers where c.Name.ToLower() == name select c")]
        public partial ValueTask<IList<Customer>> NamedLowerMember(
            string name,
            CancellationToken cancellationToken = default
        );

        /// <summary>Lower-casing, decoupled function style.</summary>
        [Query("from c in Customers where lower(c.Name) == name select c")]
        public partial ValueTask<IList<Customer>> NamedLowerFunction(
            string name,
            CancellationToken cancellationToken = default
        );

        /// <summary>Prefix, C# member style (starts_with in SQL: no LIKE escaping).</summary>
        [Query("from c in Customers where c.Name.StartsWith(prefix) select c")]
        public partial ValueTask<IList<Customer>> NamedFromMember(
            string prefix,
            CancellationToken cancellationToken = default
        );

        /// <summary>Prefix, decoupled function style: a LIKE pattern.</summary>
        [Query("from c in Customers where like(c.Name, pattern) select c")]
        public partial ValueTask<IList<Customer>> NamedLikeFunction(
            string pattern,
            CancellationToken cancellationToken = default
        );

        /// <summary>A function the context declares with [SqlFunction], checked for arity and types.</summary>
        [Query("from c in Customers where upper(c.Name) == name select c")]
        public partial ValueTask<IList<Customer>> NamedUpperDeclared(
            string name,
            CancellationToken cancellationToken = default
        );

        /// <summary>By signature: the member Name.</summary>
        public partial ValueTask<Customer?> FindByName(
            string name,
            CancellationToken cancellationToken = default
        );
    }
}
