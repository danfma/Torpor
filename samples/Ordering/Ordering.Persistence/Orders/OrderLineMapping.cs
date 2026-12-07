using System;
using Ordering.Domain.Orders;
using Torpor.Mapping;

namespace Ordering.Persistence.Orders;

public sealed class OrderLineMapping : ClassMapping<OrderLine>
{
    public OrderLineMapping()
    {
        Table("order_lines");
        Id<Guid>("_id");
        Field<string>("_description");
        Field<int>("_quantity");

        // The foreign key, order_id by convention; the order's Lines collection is its inverse side.
        ManyToOne<Order, OrderId>("_order");
    }
}
