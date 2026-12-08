using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Ordering.Domain.Orders;

namespace Ordering.EntityFrameworkCore.Orders;

/// <summary>
/// Maps <see cref="Order"/> to the same <c>orders</c> table and columns as the Torpor mapping, with
/// value converters for the value objects and a complex property for <c>Money</c>. EF Core reads
/// and writes the backing fields (its default access mode), so the domain keeps its private state.
/// </summary>
public sealed class OrderEntityConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(order => order.Id);

        // Phases 2 and 3 gave Order a customer and lines; the baselines measure the order alone, and
        // EF Core would otherwise discover OrderLine and Customer as entities and refuse the model.
        builder.Ignore(order => order.Customer);
        builder.Ignore(order => order.CustomerId);
        builder.Ignore(order => order.Lines);

        builder
            .Property(order => order.Id)
            .HasColumnName("id")
            .HasConversion<OrderIdConverter>()
            .ValueGeneratedNever();

        builder
            .Property(order => order.Number)
            .HasColumnName("number")
            .HasConversion<OrderNumberConverter>();

        builder
            .Property(order => order.Status)
            .HasColumnName("status")
            .HasConversion<OrderStatusConverter>();

        builder.Property(order => order.Notes).HasColumnName("notes");
        builder.Property(order => order.PlacedAt).HasColumnName("placed_at");
        builder.Property(order => order.Version).HasColumnName("version");

        // The customer and the lines the sample gained after this baseline was written stay outside
        // the model: the baseline keeps reading and writing the eight columns it always did.
        builder.Ignore(order => order.Customer);
        builder.Ignore(order => order.CustomerId);
        builder.Ignore(order => order.Lines);

        builder.ComplexProperty(
            order => order.Total,
            total =>
            {
                total.Property(money => money.Amount).HasColumnName("total_amount");

                total
                    .Property(money => money.Currency)
                    .HasColumnName("total_currency")
                    .HasConversion<CurrencyCodeConverter>();
            }
        );
    }
}
