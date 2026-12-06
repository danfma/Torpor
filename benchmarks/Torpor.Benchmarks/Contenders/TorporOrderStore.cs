using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Contenders;

/// <summary>The benchmark operations through Torpor's public session API, one session per operation.</summary>
public sealed class TorporOrderStore(SessionFactory sessions)
{
    public async Task<Order?> FindAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        return await session.GetAsync<Order, OrderId>(id);
    }

    // Torpor has no query API yet, so loading N orders is N gets by id in one session.
    public async Task<int> FindManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var session = sessions.OpenSession();

        var found = 0;

        foreach (var id in ids)
        {
            if (await session.GetAsync<Order, OrderId>(id) is not null)
            {
                found++;
            }
        }

        return found;
    }

    public async Task AnnotateAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        var order = await session.GetAsync<Order, OrderId>(id)
            ?? throw new InvalidOperationException($"Order {id.Value} is not seeded.");

        order.Annotate(OrderNotes.Next(order.Notes));

        await session.FlushAsync();
    }

    /// <summary>Adds <paramref name="count"/> new orders and flushes them once.</summary>
    public async Task InsertNewAsync(int count)
    {
        await using var session = sessions.OpenSession();

        foreach (var order in NewOrders.Create(count))
        {
            session.Add(order);
        }

        await session.FlushAsync();
    }

    /// <summary>Loads each order by id, changes its notes, and flushes every change once.</summary>
    public async Task AnnotateManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var session = sessions.OpenSession();

        foreach (var id in ids)
        {
            var order = await session.GetAsync<Order, OrderId>(id)
                ?? throw new InvalidOperationException($"Order {id.Value} is not seeded.");

            order.Annotate(OrderNotes.Next(order.Notes));
        }

        await session.FlushAsync();
    }

    public async Task LoadUnchangedAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        await session.GetAsync<Order, OrderId>(id);
        await session.FlushAsync();
    }

    /// <summary>Reads one scalar through native SQL; every interpolation hole is a typed parameter.</summary>
    public async Task<int> VersionAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        return await session
            .CreateSQLQuery($"SELECT version FROM orders WHERE id = {id.Value}")
            .UniqueResultAsync<int>();
    }

    public async Task<int> StampNotesAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        return await session
            .CreateSQLQuery($"UPDATE orders SET notes = {OrderNotes.Stamped} WHERE id = {id.Value}")
            .ExecuteUpdateAsync();
    }
}
