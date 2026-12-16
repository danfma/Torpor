using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Loading;

/// <summary>
/// Loading a parent with its children through Torpor's public session API, one session per
/// operation, as the application does today: a collection is lazy and loads on first use, one
/// statement per owner; a many-to-one is a reference that loads through
/// <c>InitializeAsync</c> or a query's <c>Fetch</c>, one statement for all the distinct targets not
/// yet tracked. The checksums are those of <see cref="HandWrittenLoading"/>.
/// </summary>
public sealed class TorporLoading(SessionFactory sessions)
{
    /// <summary>Gets one order, then loads its lines.</summary>
    public async Task<int> ChildrenOfOneAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        var order = await session.GetAsync<Order, OrderId>(id)
            ?? throw new InvalidOperationException($"Order {id.Value} is not seeded.");

        return await SumLinesAsync(session, order);
    }

    /// <summary>Lists orders by a criteria query, then loads each one's lines.</summary>
    public async Task<int> ChildrenOfManyAsync(OrderId[] ids)
    {
        await using var session = sessions.OpenSession();

        var sum = 0;

        foreach (var order in await ListAsync(session, ids))
        {
            sum += await SumLinesAsync(session, order);
        }

        return sum;
    }

    /// <summary>(a) with a fetch: <c>GetAsync(id, OrderAssociations.Lines)</c> (ADR-0017, Decision 5).</summary>
    public async Task<int> ChildrenOfOneFetchAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        var order = await session.GetAsync(id, OrderAssociations.Lines)
            ?? throw new InvalidOperationException($"Order {id.Value} is not seeded.");

        return order.Lines.Sum(line => line.Quantity);
    }

    /// <summary>(b) with a fetch: the same criteria with <c>Fetch(OrderAssociations.Lines)</c>.</summary>
    public async Task<int> ChildrenOfManyFetchAsync(OrderId[] ids)
    {
        await using var session = sessions.OpenSession();

        var orders = await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .OrderBy(OrderColumns.Id)
            .Fetch(OrderAssociations.Lines)
            .ListAsync();

        return orders.Sum(order => order.Lines.Sum(line => line.Quantity));
    }

    /// <summary>
    /// Lists orders by a criteria query, then loads their customers with one statement (a reference never
    /// loads on first use, ADR-0022) and reads each customer's name, as the hand-written contenders do.
    /// </summary>
    public async Task<int> ParentsOfManyAsync(OrderId[] ids)
    {
        await using var session = sessions.OpenSession();

        var orders = await ListAsync(session, ids);

        await session.InitializeAsync(orders, OrderAssociations.Customer);

        return orders.Sum(order => order.Customer.TargetOrDefault?.Name.Length ?? 0);
    }

    /// <summary>
    /// (c) with a fetch: the same criteria with <c>Fetch(OrderAssociations.Customer)</c>. Sends two
    /// statements (two round trips), like <see cref="ParentsOfManyAsync"/>, so its hand-written
    /// counterpart is <c>NpgsqlAny</c>.
    /// </summary>
    public async Task<int> ParentsOfManyFetchAsync(OrderId[] ids)
    {
        await using var session = sessions.OpenSession();

        var orders = await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .OrderBy(OrderColumns.Id)
            .Fetch(OrderAssociations.Customer)
            .ListAsync();

        return orders.Sum(order => order.Customer.TargetOrDefault?.Name.Length ?? 0);
    }

    private static async Task<int> SumLinesAsync(ISession session, Order order)
    {
        await session.InitializeAsync(order.Lines);

        return order.Lines.Sum(line => line.Quantity);
    }

    private static async Task<IList<Order>> ListAsync(ISession session, OrderId[] ids) =>
        await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .OrderBy(OrderColumns.Id)
            .ListAsync();
}
