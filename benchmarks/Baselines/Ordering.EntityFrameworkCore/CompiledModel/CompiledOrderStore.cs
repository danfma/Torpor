using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;

namespace Ordering.EntityFrameworkCore.CompiledModel;

/// <summary>
/// The benchmark operations over <see cref="CompiledOrderingContext"/>: compiled model plus
/// <see cref="EF.CompileAsyncQuery{TContext, TParam1, TResult}(System.Linq.Expressions.Expression{Func{TContext, TParam1, TResult}})"/>.
/// Precompiled queries (EF Core 10.0.15) cannot be used with this domain: the generated code casts
/// the entity to <c>IInjectableService</c>, which does not compile for a sealed entity (CS0030), and
/// the generation itself fails on <c>Order</c> ("Expression must be writeable"). Reads use no
/// tracking (the idiomatic read); a change uses tracking.
/// </summary>
public sealed class CompiledOrderStore(IDbContextFactory<CompiledOrderingContext> contexts)
{
    private static readonly Func<CompiledOrderingContext, OrderId, Task<Order?>> Find =
        EF.CompileAsyncQuery(
            (CompiledOrderingContext context, OrderId id) =>
                context.Orders.AsNoTracking().FirstOrDefault(order => order.Id == id)
        );

    private static readonly Func<CompiledOrderingContext, OrderId, Task<Order>> Load =
        EF.CompileAsyncQuery(
            (CompiledOrderingContext context, OrderId id) =>
                context.Orders.First(order => order.Id == id)
        );

    public async Task<Order?> FindAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        return await Find(context, id);
    }

    public async Task<int> FindManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var context = contexts.CreateDbContext();

        var found = 0;

        foreach (var id in ids)
        {
            if (await Find(context, id) is not null)
            {
                found++;
            }
        }

        return found;
    }

    public async Task AnnotateAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        var order = await Load(context, id);

        order.Annotate(OrderNotes.Next(order.Notes));

        await context.SaveChangesAsync();
    }

    /// <summary>Adds <paramref name="count"/> new orders and saves them once.</summary>
    public async Task InsertNewAsync(int count)
    {
        await using var context = contexts.CreateDbContext();

        context.Orders.AddRange(NewOrders.Create(count));

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Loads each order by id with tracking, changes its notes, and saves every change once.
    /// </summary>
    public async Task AnnotateManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var context = contexts.CreateDbContext();

        foreach (var id in ids)
        {
            var order = await Load(context, id);

            order.Annotate(OrderNotes.Next(order.Notes));
        }

        await context.SaveChangesAsync();
    }

    public async Task LoadUnchangedAsync(OrderId id)
    {
        await using var context = contexts.CreateDbContext();

        await Load(context, id);
        await context.SaveChangesAsync();
    }
}
