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
        [Query("from o in Orders where o.Status == status select o")]
        public partial ValueTask<IList<Customer>> CustomersByStatus(OrderStatus status);

        // Query syntax error (Roslyn's own diagnostic).
        [Query("from o in Orders where o.Status == status orderby o.PlacedAt select")]
        public partial ValueTask<IList<Order>> SyntaxError(OrderStatus status);

        // Query: an unknown property.
        [Query("from o in Orders where o.Stauts == status select o")]
        public partial ValueTask<IList<Order>> UnknownProperty(OrderStatus status);

        // Query: a component compared as a whole.
        [Query("from o in Orders where o.Total > minimum select o")]
        public partial ValueTask<IList<Order>> ComponentCompared(decimal minimum);

        // Query: a source that is not a repository of the context (the entity type name).
        [Query("from o in Order where o.Status == status select o")]
        public partial ValueTask<IList<Order>> NotARepository(OrderStatus status);

        // Query: a literal.
        [Query("from o in Orders where o.Total.Amount > 100m select o")]
        public partial ValueTask<IList<Order>> LiteralRefused();

        // Query: a wrong parameter type, an identifier that is no parameter, and an unused parameter.
        [Query("from o in Orders where o.Total.Amount > minimum && o.Status == statsu select o")]
        public partial ValueTask<IList<Order>> WrongParameters(int minimum, OrderStatus status);

        // Query: clauses criteria cannot run, each named.
        [Query("from o in Orders join c in Customers on o.CustomerId equals c.Id select o")]
        public partial ValueTask<IList<Order>> JoinRefused();

        [Query("from o in Orders select new { o.Number }")]
        public partial ValueTask<IList<Order>> ProjectionRefused();

        [Query("from o in Orders where o.Notes.StartsWith(prefix) select o")]
        public partial ValueTask<IList<Order>> MethodCallRefused(string prefix);

        [Query("from o in Orders group o by o.Status into g select g")]
        public partial ValueTask<IList<Order>> GroupRefused();

        // Query: an exact location inside a concatenation of literals.
        [Query("from o in Orders " + "where o.PlacedOn == since " + "select o")]
        public partial ValueTask<IList<Order>> ConcatenatedLocation(DateTimeOffset since);

        // Query: a raw string literal, single line, still located exactly.
        [Query("""from o in Orders where o.Numbr == number select o""")]
        public partial ValueTask<IList<Order>> RawLocation(OrderNumber number);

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
