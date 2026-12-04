using System;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;

namespace Ordering.Benchmarks;

/// <summary>
/// The orders every insert benchmark adds: new identifiers each time, and one order number that
/// marks them, so the rows can be deleted between iterations without touching the seed. Linked into
/// each baseline project, so every library inserts the same orders.
/// </summary>
internal static class NewOrders
{
    /// <summary>The order number of every inserted order; no seeded row has it.</summary>
    public const string Number = "bench-insert";

    public static Order[] Create(int count)
    {
        var orders = new Order[count];

        for (var index = 0; index < count; index++)
        {
            orders[index] = new Order(
                OrderId.From(Guid.NewGuid()),
                OrderNumber.From(Number),
                Money.From(99.9m, CurrencyCode.From("BRL"))
            );
        }

        return orders;
    }
}
