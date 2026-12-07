using System;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;
using Ordering.Persistence.Pricing;
using Torpor.Mapping;

namespace Ordering.Persistence.Orders;

public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        Table("orders");
        Id<OrderId>("_id").ConvertedBy<OrderIdConverter, Guid>();
        Property(order => order.Number).ConvertedBy<OrderNumberConverter, string>();
        Field<OrderStatus>("_status").ConvertedBy<OrderStatusConverter, string>();
        Field<string?>("_notes");
        Field<DateTimeOffset?>("_placedAt");
        Field<int>("_version").DeclaredOn<VersionedEntity>();

        Component<Money>("_total", total =>
        {
            total.Property(money => money.Amount);
            total.Property(money => money.Currency).ConvertedBy<CurrencyCodeConverter, string>();
        });

        // Nullable: an order exists before it is assigned to a customer (customer_id, by convention).
        ManyToOne<Customer?, CustomerId>("_customer");
    }
}
