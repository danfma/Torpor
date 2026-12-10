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
        // Text in snake_case ("draft", "placed"), by the names the generator computes at compile time.
        Field<OrderStatus>("_status").AsString(EnumNaming.SnakeCase);
        Field<string?>("_notes");
        Field<DateTimeOffset?>("_placedAt");
        Version<int>("_version").DeclaredOn<VersionedEntity>();

        Component<Money>("_total", total =>
        {
            total.Property(money => money.Amount);
            total.Property(money => money.Currency).ConvertedBy<CurrencyCodeConverter, string>();
        });

        // Nullable: an order exists before it is assigned to a customer (customer_id, by convention).
        ManyToOne<Customer?, CustomerId>("_customer");

        // The lines belong to the order: saved with it, deleted with it, and deleted when removed from it.
        OneToMany<OrderLine>("_lines")
            .Inverse("_order")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            // Reading the lines of one listed order loads those of up to 24 others in the same statement.
            .BatchSize(25);
    }
}
