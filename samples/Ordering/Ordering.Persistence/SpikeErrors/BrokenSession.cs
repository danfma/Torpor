using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Torpor.Contexts;

namespace Ordering.Persistence.SpikeErrors;

// Compiled only with -p:SpikeErrors=true: every method below is a deliberate error, to show the
// generator's diagnostics (docs/design/session-context-spike.md, section 2).
[Aggregate(typeof(Order))]
[Aggregate(typeof(OrderNote))]
public sealed partial class BrokenSession
{
    public sealed partial class OrderRepository
    {
        // A parameter that matches no mapped member.
        public partial ValueTask<IList<Order>> FindByState(
            OrderStatus state,
            CancellationToken cancellationToken = default
        );

        // A parameter of the wrong type.
        public partial ValueTask<IList<Order>> FindByStatus(
            string status,
            CancellationToken cancellationToken = default
        );

        // A return type no query can produce.
        public partial Task<List<Order>> FindByNumber(OrderNumber number);

        // A return type the query cannot produce: it reads orders.
        [Hql("from Order o where o.Status = :status")]
        public partial ValueTask<IList<Customer>> CustomersByStatus(OrderStatus status);

        // HQL syntax error.
        [Hql("from Order o where o.Status = :status order o.PlacedAt")]
        public partial ValueTask<IList<Order>> SyntaxError(OrderStatus status);

        // HQL unknown property.
        [Hql("from Order o where o.Stauts = :status")]
        public partial ValueTask<IList<Order>> UnknownHqlProperty(OrderStatus status);

        // HQL: a component compared as a whole (the spike's original example, o.Total > :minimum).
        [Hql("from Order o where o.Total > :minimum")]
        public partial ValueTask<IList<Order>> ComponentCompared(decimal minimum);

        // HQL: an entity that is not an aggregate of the context.
        [Hql("from OrderLine l where l.Quantity > :minimum")]
        public partial ValueTask<IList<Order>> NotAnAggregate(int minimum);

        // HQL: a literal, outside the subset.
        [Hql("from Order o where o.Total.Amount > 100")]
        public partial ValueTask<IList<Order>> LiteralOutsideSubset();

        // HQL: a parameter of the wrong type, a parameter the method does not have, and one it does not use.
        [Hql("from Order o where o.Total.Amount > :minimum and o.Status = :status")]
        public partial ValueTask<IList<Order>> WrongHqlParameter(int minimum, string unused);

        // SQL: an unknown entity in a placeholder.
        [Sql("SELECT {Ordr.*} FROM {Ordr}")]
        public partial ValueTask<IList<Order>> UnknownSqlEntity();

        // SQL: an unknown property in a placeholder.
        [Sql("SELECT {o.*} FROM {Order o} WHERE {o.PlacedOn} > :since")]
        public partial ValueTask<IList<Order>> UnknownSqlProperty(DateTimeOffset since);
    }
}

public static class WrongIdentifier
{
    // The typed Get: an identifier of another entity does not compile (a C# error, not a generator one).
    public static ValueTask<Order?> Load(BrokenSession session, CustomerId id) =>
        session.Orders.GetAsync(id);
}
