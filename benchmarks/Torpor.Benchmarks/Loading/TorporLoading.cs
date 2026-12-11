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
/// operation, as the application does today: every association is lazy and loads on first use, one
/// statement per owner (the collection) or per distinct target (the many-to-one). The checksums
/// are those of <see cref="HandWrittenLoading"/>.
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

    /// <summary>Lists orders by a criteria query, then reads each one's customer key (a reference never loads the customer).</summary>
    public async Task<int> ParentsOfManyAsync(OrderId[] ids)
    {
        await using var session = sessions.OpenSession();

        return (await ListAsync(session, ids)).Sum(order => order.Customer.HasValue ? 1 : 0);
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
