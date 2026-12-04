using Microsoft.EntityFrameworkCore;
using Ordering.Domain.Orders;
using Ordering.EntityFrameworkCore.Orders;

namespace Ordering.EntityFrameworkCore.RuntimeBuiltModel;

/// <summary>
/// The Ordering context EF Core builds its model for at run time (no compiled model), with the same
/// mapping as the compiled one.
/// </summary>
public sealed class OrderingContext(DbContextOptions<OrderingContext> options) : DbContext(options)
{
    public DbSet<Order> Orders { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfiguration(new OrderEntityConfiguration());
}
