using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Torpor.Contexts;

namespace Ordering.Persistence;

/// <summary>
/// The typed entry point to the Ordering aggregates (ADR-0023): a facade over a session, with one
/// repository per root. The generator adds the base class, the constructor taking the session and
/// the <c>Orders</c> and <c>Customers</c> properties. Order lines are not listed: they are reached
/// through their order.
/// </summary>
[Aggregate(typeof(Order))]
[Aggregate(typeof(Customer))]
public sealed partial class OrderingSession;
