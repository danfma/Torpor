using System;
using System.Collections.Generic;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Sessions;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// One way of loading owners with their children, run through the session's public seams only
/// (<c>Query</c>, <c>Fetch</c>, <c>List</c>, <c>Get</c>, <c>Initialize</c>) over a
/// <see cref="ReadWorld"/>, with the bytes of its two windows measured.
/// </summary>
internal static class ReadShape
{
    /// <summary>Loads the owners and every one's children once, on a session of its own.</summary>
    /// <param name="world">The scripted database.</param>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="owners">The orders listed; one for a get by key.</param>
    /// <param name="children">The lines of each order.</param>
    /// <returns>The bytes of the query and of the first use of the collections.</returns>
    public static ReadBytes Run(ReadWorld world, ReadStrategy strategy, int owners, int children)
    {
        using var session = world.OpenSession(owners, children);

        var keys = ReadWorld.KeysOf(owners);
        var loaded = new List<Order>(owners);

        var query = FlushMeter.BytesAllocatedBy(() => Query(session, strategy, keys, loaded));
        var loading = FlushMeter.BytesAllocatedBy(() => Initialize(session, loaded));

        Verify(loaded, owners, children);

        return new ReadBytes(query, loading);
    }

    private static void Query(
        ISession session,
        ReadStrategy strategy,
        OrderId[] keys,
        List<Order> loaded
    )
    {
        if (strategy == ReadStrategy.GetWithFetch)
        {
            loaded.Add(session.Get(keys[0], OrderAssociations.Lines)!);

            return;
        }

        var criteria = session
            .Query<Order>()
            .Where(OrderColumns.Id.In(keys))
            .OrderBy(OrderColumns.Id);

        var orders =
            strategy == ReadStrategy.Fetch
                ? criteria.Fetch(OrderAssociations.Lines).List()
                : criteria.List();

        loaded.AddRange(orders);
    }

    private static void Initialize(ISession session, List<Order> orders)
    {
        for (var index = 0; index < orders.Count; index++)
        {
            session.Initialize(orders[index].Lines);
        }
    }

    /// <summary>A probe that loaded nothing measures nothing: every order must hold all its lines.</summary>
    private static void Verify(List<Order> orders, int owners, int children)
    {
        if (orders.Count != owners)
        {
            throw new InvalidOperationException($"Expected {owners} orders, read {orders.Count}.");
        }

        foreach (var order in orders)
        {
            var count = 0;

            foreach (var line in order.Lines)
            {
                count += line.Quantity > 0 ? 1 : 0;
            }

            if (count != children)
            {
                throw new InvalidOperationException($"Expected {children} lines, read {count}.");
            }
        }
    }
}
