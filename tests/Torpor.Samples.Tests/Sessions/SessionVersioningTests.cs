using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// Optimistic concurrency over the fake database (ADR-0010): the version in the <c>UPDATE</c> and
/// <c>DELETE</c> statements, its increment, and a stale write (0 rows affected) as
/// <see cref="StaleObjectStateException"/>. An order is versioned (the rows load with version 3);
/// a customer is not.
/// </summary>
public sealed class SessionVersioningTests
{
    private const string UpdateOrder =
        "UPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    private const string GuardOrder =
        "UPDATE \"orders\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3";

    private const string DeleteOrder =
        "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"version\" = $2";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task VersionedCriteriaPageAndCountCoexistWithCheckedUpdatesAndDeletes(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Order>()
            .Where(OrderColumns.Version.Eq(3))
            .OrderBy(OrderColumns.Version.Desc())
            .OrderBy(OrderColumns.Id)
            .Skip(1)
            .Take(2);

        var rows = api == SessionApi.Sync ? query.List() : await query.ListAsync();
        var order = rows.Single();
        var select = scenario.Database.Commands.Single();

        await Assert.That(order.Version).IsEqualTo(3);

        await Assert
            .That(await session.Get<Order, OrderId>(api, order.Id))
            .IsSameReferenceAs(order);

        await Assert
            .That(select.Sql)
            .IsEqualTo(
                "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" FROM \"orders\" WHERE \"version\" = $1 ORDER BY \"version\" DESC, \"id\" ASC LIMIT $2 OFFSET $3"
            );

        await Assert.That(select.ParameterText).IsEqualTo("Int32:3 | Int32:2 | Int32:1");

        order.Annotate("changed through criteria");
        scenario.Database.ReturnsRow([("count", 5L)]);

        var count = api == SessionApi.Sync ? query.Count() : await query.CountAsync();
        var update = scenario.Database.Commands[1];
        var countCommand = scenario.Database.Commands[2];

        await Assert.That(count).IsEqualTo(5L);
        await Assert.That(order.Version).IsEqualTo(4);
        await Assert.That(update.Sql).IsEqualTo(UpdateOrder);

        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:changed through criteria | Int32:4 | Guid:{Id} | Int32:3");

        await Assert
            .That(countCommand.Sql)
            .IsEqualTo("SELECT COUNT(*) FROM \"orders\" WHERE \"version\" = $1");

        await Assert.That(countCommand.ParameterText).IsEqualTo("Int32:3");

        scenario.Database.ReturnsNoOrderLines();
        session.Delete(order);
        await session.Flush(api);

        var delete = scenario.Database.Commands[^1];

        await Assert.That(delete.Sql).IsEqualTo(DeleteOrder);
        await Assert.That(delete.ParameterText).IsEqualTo($"Guid:{Id} | Int32:4");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateSetsTheNextVersionAndChecksTheLoadedOne(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("handle with care");
        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        await Assert.That(update.Sql).IsEqualTo(UpdateOrder);

        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:handle with care | Int32:4 | Guid:{Id} | Int32:3");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheInMemoryVersionAdvancesWhenTheFlushSucceedsAndTheNextUpdateChecksIt(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("first");

        await Assert.That(order.Version).IsEqualTo(3);

        await session.Flush(api);

        await Assert.That(order.Version).IsEqualTo(4);

        order.Annotate("second");
        await session.Flush(api);

        await Assert.That(order.Version).IsEqualTo(5);

        await Assert
            .That(scenario.Database.Commands[2].ParameterText)
            .IsEqualTo($"String:second | Int32:5 | Guid:{Id} | Int32:4");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityWithNoOtherChangeIsNotWrittenAndItsVersionStays(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(order!.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushLeavesTheInMemoryVersionAlone(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.FailsCommand(failure: new FakeDbException("deadlock", "40P01"));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<FakeDbException>()
            .WithMessageContaining("deadlock");

        await Assert.That(order.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewEntityIsInsertedWithItsCurrentVersion(SessionApi api)
    {
        var scenario = new SessionScenario();

        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);
        await session.Flush(api);

        var insert = scenario.Database.Commands[0];

        await Assert.That(insert.Sql).StartsWith("INSERT INTO \"orders\"");
        await Assert.That(insert.ParameterText).Contains("Int32:0");
        await Assert.That(order.Version).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteChecksTheLoadedVersion(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        await session.Flush(api);

        var delete = scenario.Database.Commands[2];

        await Assert.That(delete.Sql).IsEqualTo(DeleteOrder);
        await Assert.That(delete.ParameterText).IsEqualTo($"Guid:{Id} | Int32:3");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateThatAffectsNoRowThrowsWithoutDiscardingTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.AffectsRows(0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));
        await Assert.That(stale.Message).Contains("Ordering.Domain.Orders.Order");
        await Assert.That(stale.Message).Contains(OrderId.From(Id).ToString()!);

        // The outcome is known (nothing was written), so the session is not discarded: the version
        // stays and the update is still pending, so a flush that finds the row sends it again. That
        // retry only shows the outcome is known; the way to recover from a stale write is a new
        // session (ADR-0010, Decision 4).
        await Assert.That(order.Version).IsEqualTo(3);

        await session.Flush(api);

        await Assert.That(order.Version).IsEqualTo(4);
        await Assert.That(scenario.Database.Commands.Count(c => c.Sql == UpdateOrder)).IsEqualTo(2);
    }

    /// <summary>
    /// A provider that does not report affected rows (-1) cannot be checked, and a silent pass would
    /// disable optimistic concurrency, so a checked write throws instead (ADR-0010, Decision 3).
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionedWriteWhoseAffectedRowsAreNotReportedThrows(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.AffectsRows(-1);

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("affected rows");
    }

    /// <summary>
    /// ADR-0010, Decision 4: a stale flush leaves its writes pending, so under
    /// <see cref="FlushMode.Auto"/> every native statement flushes first and throws again. The
    /// recovery is a new session.
    /// </summary>
    [Test]
    public async Task ANativeStatementAfterAStaleFlushFlushesAgainAndThrowsAgain()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.AffectsRows(0, 0);

        await Assert.That(() => session.Flush()).Throws<StaleObjectStateException>();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1").ExecuteUpdate())
            .Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteThatAffectsNoRowThrows(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        scenario.Database.AffectsRows(0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));

        // Still marked for deletion: Get does not return it.
        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(Id))).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleWriteInAnExplicitTransactionMakesItRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleWriteAmongSeveralRollsTheImplicitTransactionBackAndNamesItsEntity(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var first = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var second = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        first!.Annotate("one");
        second!.Annotate("two");
        scenario.Database.AffectsRows(1, 0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo(OrderId.From(SecondId));
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        await Assert
            .That(
                scenario.Database.Persisted.Where(c =>
                    c.Sql.StartsWith("UPDATE", StringComparison.Ordinal)
                )
            )
            .IsEmpty();

        await Assert.That(first.Version).IsEqualTo(3);
        await Assert.That(second.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchWithOneStaleStatementRollsBackInsteadOfCommittingTheOthers(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();
        var first = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var second = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        first!.Annotate("one");
        second!.Annotate("two");
        scenario.Database.AffectsRows(1, 0);

        var stale = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo(OrderId.From(SecondId));
        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        await Assert
            .That(
                scenario.Database.Persisted.Where(c =>
                    c.Sql.StartsWith("UPDATE", StringComparison.Ordinal)
                )
            )
            .IsEmpty();

        // Not discarded: the writes are pending, and a flush that finds both rows commits them.
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,begin,commit");
        await Assert.That(first.Version).IsEqualTo(4);
        await Assert.That(second.Version).IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedEntityThatAffectsNoRowThrows(SessionApi api)
    {
        var scenario = new SessionScenario(register: catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            catalog.Add<PagePersistence, Page, string, PageSnapshot>();
        });

        scenario.Database.ReturnsRow([("slug", "home"), ("title", "Home")]);

        await using var session = scenario.Factory.OpenSession();
        var page = await session.Get<Page, string>(api, "home");

        page!.Retitle("Start");
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("UPDATE \"pages\"");
        await Assert.That(scenario.Database.Commands[1].Sql).DoesNotContain("version");

        // The update stays pending, so a flush that finds the row sends it again; then the delete.
        await session.Flush(api);

        session.Delete(page);
        scenario.Database.AffectsRows(0);

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();

        await Assert
            .That(scenario.Database.Commands[3].Sql)
            .IsEqualTo("DELETE FROM \"pages\" WHERE \"slug\" = $1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ChangingACollectionGuardsAndIncrementsTheOwner(SessionApi api)
    {
        var scenario = new SessionScenario();

        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);
        await session.Flush(api);

        order.AddLine(new OrderLine(Guid.NewGuid(), "pen", 2));
        await session.Flush(api);

        var writes = scenario.Database.Commands.Skip(1).ToList();

        await Assert.That(writes).Count().IsEqualTo(2);
        await Assert.That(writes[0].Sql).IsEqualTo(GuardOrder);
        await Assert.That(writes[1].Sql).StartsWith("INSERT INTO \"order_lines\"");
        await Assert.That(order.Version).IsEqualTo(1);
    }
}
