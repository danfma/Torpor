using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Mismatches;

/// <summary>
/// Maps <see cref="Order"/> with a component field that <see cref="Money"/> does not have; the
/// component itself and the identifier match.
/// </summary>
public sealed class MisspelledComponentMapping : ClassMapping<Order>
{
    public MisspelledComponentMapping()
    {
        Table("orders");
        Id<OrderId>("_id");
        Component<Money>("_total", total => total.Field<decimal>("_amount"));
    }
}
