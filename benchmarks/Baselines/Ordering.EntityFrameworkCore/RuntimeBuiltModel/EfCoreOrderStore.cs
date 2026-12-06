using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;

namespace Ordering.EntityFrameworkCore.RuntimeBuiltModel;

/// <summary>
/// The benchmark operations with EF Core as most applications use it: LINQ queries, a model built
/// at run time, pooled contexts. Reads use no tracking (the idiomatic read); a change uses tracking.
/// </summary>
public sealed class EfCoreOrderStore(IDbContextFactory<OrderingContext> contexts)
{
    public async Task<Order?> FindAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        return await context.Orders.AsNoTracking().FirstOrDefaultAsync(order => order.Id == id);
    }

    public async Task<int> FindManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var context = contexts.CreateDbContext();

        var found = 0;

        foreach (var id in ids)
        {
            var order = await context
                .Orders.AsNoTracking()
                .FirstOrDefaultAsync(order => order.Id == id);

            if (order is not null)
            {
                found++;
            }
        }

        return found;
    }

    public async Task AnnotateAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        var order = await context.Orders.FirstAsync(order => order.Id == id);

        order.Annotate(OrderNotes.Next(order.Notes));

        await context.SaveChangesAsync();
    }

    public async Task LoadUnchangedAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        await context.Orders.FirstAsync(order => order.Id == id);
        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Reads one scalar through raw SQL. EF composes <c>SingleAsync</c> over the statement, so it
    /// sends <c>SELECT "Value" FROM (SELECT version AS "Value" ...) AS e LIMIT 2</c>.
    /// </summary>
    public async Task<int> VersionAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        return await context
            .Database.SqlQuery<int>(
                $"SELECT version AS \"Value\" FROM orders WHERE id = {id.Value}"
            )
            .SingleAsync();
    }

    public async Task<int> StampNotesAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        return await context.Database.ExecuteSqlAsync(
            $"UPDATE orders SET notes = {OrderNotes.Stamped} WHERE id = {id.Value}"
        );
    }
}
