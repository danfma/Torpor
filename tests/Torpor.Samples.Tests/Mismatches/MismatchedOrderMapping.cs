using Ordering.Domain.Orders;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Mismatches;

/// <summary>
/// Compiles, because the build cannot see private fields, but does not match <see cref="Order"/>:
/// a misspelled field, a wrong field type, and a base-class field without <c>DeclaredOn</c>.
/// </summary>
public sealed class MismatchedOrderMapping : ClassMapping<Order>
{
    public MismatchedOrderMapping()
    {
        Table("orders");
        Id<OrderId>("_identifier");
        Field<long>("_notes");
        Field<int>("_version");
    }
}
