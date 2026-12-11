using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ReadOnly;

/// <summary>
/// Read-only queries against PostgreSQL under JIT and Native AOT (ADR-0032, slice 2): a read-only
/// listing whose picked row is promoted and written with the version it was listed with, a
/// read-only fetch, and a <c>[Sql]</c> method that reads read-only. Every scenario reads rows of a
/// note of its own, so scenarios run in parallel and on a reused database.
/// </summary>
public abstract class ReadOnlyScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyListingThenAnEditOfOneRowPromotesItAndWritesOnlyThatRow(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var note = Note();
        var (first, second) = await InsertTwoAsync(scenario, note);

        await using var session = scenario.Factory.OpenSession();
        var listed = await List(ListingOf(session, note).SetReadOnly(true), api);

        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();

        var unpicked = listed.Single(order => order.Id.Value == second);

        // A change to a read-only row is ignored without notice.
        unpicked.Annotate("never written");

        var picked = await session.Get<Order, OrderId>(api, OrderId.From(first));

        await Assert.That(listed).Contains(picked!);
        await Assert.That(session.IsReadOnly(picked!)).IsFalse();

        picked!.Annotate("edited");
        await session.Flush(api);

        await Assert.That(UpdatesIn(scenario)).IsEqualTo(1);
        await Assert.That((await scenario.Orders.FindAsync(first))!.Notes).IsEqualTo("edited");
        await Assert.That((await scenario.Orders.FindAsync(first))!.Version).IsEqualTo(1);
        await Assert.That((await scenario.Orders.FindAsync(second))!.Notes).IsEqualTo(note);
        await Assert.That((await scenario.Orders.FindAsync(second))!.Version).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEditOfAListedRowChangedSinceTheListingFailsItsVersionCheck(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var note = Note();
        var (first, _) = await InsertTwoAsync(scenario, note);

        await using var session = scenario.Factory.OpenSession();

        await List(ListingOf(session, note).SetReadOnly(true), api);
        await ChangeElsewhereAsync(first);

        // The promotion takes the instance as it was listed, version 0, as the state to compare with.
        var picked = await session.Get<Order, OrderId>(api, OrderId.From(first));

        picked!.Annotate("edited");

        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That((await scenario.Orders.FindAsync(first))!.Notes)
            .IsEqualTo("changed elsewhere");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyFetchReadsAnOrderAndItsLinesReadOnlyAndWritesNoChange(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await using (var writer = scenario.Factory.OpenSession())
        {
            var order = NewOrder(id, Note());

            order.AddLine(new OrderLine(Guid.NewGuid(), "first", 1));
            order.AddLine(new OrderLine(Guid.NewGuid(), "second", 2));
            writer.Add(order);
            await writer.Flush(api);
        }

        await using var session = scenario.Factory.OpenSession();
        var query = session
            .Query<Order>()
            .Where(OrderColumns.Id.Eq(OrderId.From(id)))
            .Fetch(OrderAssociations.Lines)
            .SetReadOnly(true);
        var fetched =
            api == SessionApi.Sync ? query.UniqueResult() : await query.UniqueResultAsync();

        await Assert.That(LazyCollections.IsInitialized(fetched!.Lines)).IsTrue();
        await Assert.That(session.IsReadOnly(fetched)).IsTrue();
        await Assert.That(fetched.Lines.Count()).IsEqualTo(2);
        await Assert.That(fetched.Lines.All(session.IsReadOnly)).IsTrue();

        fetched.Annotate("never written");

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(UpdatesIn(scenario)).IsEqualTo(0);
        await Assert
            .That((await scenario.Orders.FindAsync(id))!.Notes)
            .IsNotEqualTo("never written");
    }

    [Test]
    public async Task ASqlMethodWithReadOnlyReadsItsNewRowsReadOnlyAndLeavesATrackedOneWritable()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var title = Note();
        var first = "ro-" + Guid.NewGuid().ToString("N");
        var second = "ro-" + Guid.NewGuid().ToString("N");

        await scenario.Topics.InsertAsync(first, title);
        await scenario.Topics.InsertAsync(second, title);

        await using var session = scenario.Factory.OpenSession();
        var tracked = await session.GetAsync<Topic, string>(first);
        var listed = await new TopicShelf(session).Topics.Titled(title);
        var read = listed.Single(topic => topic.Code == second);

        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert.That(listed).Contains(tracked!);
        await Assert.That(session.IsReadOnly(tracked!)).IsFalse();
        await Assert.That(session.IsReadOnly(read)).IsTrue();

        tracked!.Retitle("edited");
        read.Retitle("never written");
        await session.FlushAsync();

        await Assert.That(UpdatesIn(scenario)).IsEqualTo(1);
        await Assert.That(await scenario.Topics.FindTitleAsync(first)).IsEqualTo("edited");
        await Assert.That(await scenario.Topics.FindTitleAsync(second)).IsEqualTo(title);
    }

    private static ICriteria<Order> ListingOf(ISession session, string note) =>
        session.Query<Order>().Where(OrderColumns.Notes.Eq(note)).OrderBy(OrderColumns.Id);

    private static async ValueTask<IList<Order>> List(ICriteria<Order> criteria, SessionApi api) =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    /// <summary>Inserts two draft orders that carry the note.</summary>
    private static async Task<(Guid First, Guid Second)> InsertTwoAsync(
        NpgsqlScenario scenario,
        string note
    )
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await scenario.Orders.InsertAsync(first, "draft", note);
        await scenario.Orders.InsertAsync(second, "draft", note);

        return (first, second);
    }

    /// <summary>Changes an order's row in a connection of its own, as another session would.</summary>
    private async Task ChangeElsewhereAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "UPDATE orders SET notes = 'changed elsewhere', version = version + 1 WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await command.ExecuteNonQueryAsync();
    }

    private static int UpdatesIn(NpgsqlScenario scenario) =>
        scenario
            .Statements.Split('\n')
            .Count(statement => statement.StartsWith("UPDATE", StringComparison.Ordinal));

    private static Order NewOrder(Guid id, string note)
    {
        var order = new Order(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

        order.Annotate(note);

        return order;
    }

    private static string Note() => "read-only " + Guid.NewGuid().ToString("N");
}
