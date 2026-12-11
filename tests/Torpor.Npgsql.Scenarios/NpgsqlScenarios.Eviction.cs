using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios;

/// <summary>
/// <c>ISession.Evict</c>, <c>Clear</c> and <c>Contains</c> against a real PostgreSQL (ADR-0031): the
/// session forgets an entity and its pending change without a statement, and reads it anew.
/// </summary>
public abstract partial class NpgsqlScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedDirtyOrderIsNotWrittenAndAGetReadsItsRowAgain(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "draft", "fragile");

        await using var session = scenario.Factory.OpenSession();
        var evicted = await session.Get<Order, OrderId>(api, OrderId.From(id));

        evicted!.Annotate("never written");
        session.Evict(evicted);
        await session.Flush(api);

        var read = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await Assert.That(read).IsNotSameReferenceAs(evicted);
        await Assert.That(read!.Notes).IsEqualTo("fragile");
        await Assert.That(session.Contains(read)).IsTrue();
        await Assert.That(session.Contains(evicted)).IsFalse();
        await Assert.That(scenario.Statements).IsEqualTo($"{SelectOrder}\n{SelectOrder}");

        await Assert
            .That(await scenario.Orders.FindAsync(id))
            .IsEqualTo(new OrderRow(id, "2026-0042", "draft", "fragile", null, 0, 99.9m, "BRL"));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingAnOrderEvictsItsLoadedLinesAndKeepsTheirRows(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await using (var writer = scenario.Factory.OpenSession())
        {
            var order = NewOrder(id);

            order.AddLine(new OrderLine(Guid.NewGuid(), "first", 1));
            order.AddLine(new OrderLine(Guid.NewGuid(), "second", 2));
            writer.Add(order);
            await writer.Flush(api);
        }

        await using var session = scenario.Factory.OpenSession();
        var evicted = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await session.Initialize(api, evicted!.Lines);

        var lines = evicted.Lines.ToArray();

        session.Evict(evicted);

        await Assert.That(lines.Any(session.Contains)).IsFalse();

        // The lines stay readable, and removing one deletes no row: nothing tracks them.
        evicted.RemoveLine(lines[0]);
        await session.Flush(api);

        var read = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await session.Initialize(api, read!.Lines);

        await Assert.That(read.Lines.Count()).IsEqualTo(2);
        await Assert.That(read.Lines.Any(lines.Contains)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALongLoopThatFlushesAndClearsWritesEveryOrderOnce(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ids = Enumerable.Range(0, 60).Select(_ => Guid.NewGuid()).ToArray();

        foreach (var id in ids)
        {
            await scenario.Orders.InsertAsync(id, "draft", "fragile");
        }

        await using var session = scenario.Factory.OpenSession();
        Order? last = null;

        for (var index = 0; index < ids.Length; index++)
        {
            last = await session.Get<Order, OrderId>(api, OrderId.From(ids[index]));
            last!.Annotate($"pass {index}");

            if (index % 20 == 19)
            {
                await session.Flush(api);
                session.Clear();
            }
        }

        await Assert.That(session.Contains(last!)).IsFalse();
        await Assert.That(session.IsDirty()).IsFalse();

        for (var index = 0; index < ids.Length; index++)
        {
            await Assert
                .That((await scenario.Orders.FindAsync(ids[index]))!.Notes)
                .IsEqualTo($"pass {index}");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictingManyOrdersCompactsTheSessionAndTheRestStillFlush(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ids = Enumerable.Range(0, 40).Select(_ => Guid.NewGuid()).ToArray();

        foreach (var id in ids)
        {
            await scenario.Orders.InsertAsync(id, "draft", "fragile");
        }

        await using var session = scenario.Factory.OpenSession();
        var orders = new Order[ids.Length];

        for (var index = 0; index < ids.Length; index++)
        {
            orders[index] = (await session.Get<Order, OrderId>(api, OrderId.From(ids[index])))!;
            orders[index].Annotate($"pass {index}");
        }

        // Evicting the first thirty leaves most entries forgotten: the session compacts them.
        for (var index = 0; index < 30; index++)
        {
            session.Evict(orders[index]);
        }

        await session.Flush(api);

        for (var index = 0; index < ids.Length; index++)
        {
            var expected = index < 30 ? "fragile" : $"pass {index}";

            await Assert
                .That((await scenario.Orders.FindAsync(ids[index]))!.Notes)
                .IsEqualTo(expected);
            await Assert.That(session.Contains(orders[index])).IsEqualTo(index >= 30);
        }
    }
}
