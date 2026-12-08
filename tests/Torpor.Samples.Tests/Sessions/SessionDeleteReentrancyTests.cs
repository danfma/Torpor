using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A converter that calls back into the session while a flush binds the write of an entity
/// (ADR-0007, Decision 2): the entry is between states, so <c>Delete</c> of it, and <c>Add</c> of
/// one being deleted, are refused. The converter catches the refusal, so the flush completes.
/// </summary>
public sealed class SessionDeleteReentrancyTests
{
    private const string Writing = "is being written by a flush";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteOfAnEntityTheFlushIsInsertingIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);
        var refusals = new List<Exception>();

        session.Add(order);
        HookedOrderPersistence.DuringBindInsert = () =>
            Refused(refusals, () => session.Delete(order));

        await session.Flush(api);

        HookedOrderPersistence.DuringBindInsert = null;

        await AssertRefusedOnce(refusals);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted[0].Sql).StartsWith("INSERT INTO");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteOfAnEntityTheFlushIsUpdatingIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        HookedOrderPersistence.DuringBindUpdate = () =>
            Refused(refusals, () => session.Delete(order));

        await session.Flush(api);

        HookedOrderPersistence.DuringBindUpdate = null;

        await AssertRefusedOnce(refusals);
        await Assert.That(scenario.Database.Persisted[^1].Sql).StartsWith("UPDATE \"orders\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeleteOfAnEntityTheFlushIsDeletingIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        HookedOrderPersistence.DuringBindId = OnTheDeleteBind(() =>
            Refused(refusals, () => session.Delete(order!))
        );

        await session.Flush(api);

        HookedOrderPersistence.DuringBindId = null;

        await AssertRefusedOnce(refusals);
        await Assert.That(scenario.Database.Persisted[^1].Sql).StartsWith("DELETE FROM");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddOfAnEntityTheFlushIsDeletingIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        HookedOrderPersistence.DuringBindId = OnTheDeleteBind(() =>
            Refused(refusals, () => session.Add(order!))
        );

        await session.Flush(api);

        HookedOrderPersistence.DuringBindId = null;

        await AssertRefusedOnce(refusals);
        await Assert.That(scenario.Database.Persisted[^1].Sql).StartsWith("DELETE FROM");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackerCreatedWhileTheFlushInsertsIsWrittenExactlyOnce(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrdersAndLabels);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));

        // The session has not touched labels yet: the converter creates their tracker mid-flush.
        HookedOrderPersistence.DuringBindInsert = () => session.Add(new Label(Guid.NewGuid()));

        await session.Flush(api);

        HookedOrderPersistence.DuringBindInsert = null;

        await session.Flush(api);

        await Assert.That(CountOf(scenario, "INSERT INTO \"orders\"")).IsEqualTo(1);
        await Assert.That(CountOf(scenario, "INSERT INTO \"labels\"")).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackerCreatedWhileTheFlushDeletesIsWrittenExactlyOnce(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrdersAndLabels);
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(order!);
        HookedOrderPersistence.DuringBindId = OnTheDeleteBind(() =>
            session.Delete(new Label(Guid.NewGuid()))
        );

        await session.Flush(api);

        HookedOrderPersistence.DuringBindId = null;

        await session.Flush(api);

        await Assert.That(CountOf(scenario, "DELETE FROM \"orders\"")).IsEqualTo(1);
        await Assert.That(CountOf(scenario, "DELETE FROM \"labels\"")).IsEqualTo(1);
    }

    /// <summary>
    /// The identifier is bound twice: first by the select that loads the lines the delete cascades
    /// to (ADR-0009, Decision 5), then by the DELETE, the write the hook targets.
    /// </summary>
    private static Action OnTheDeleteBind(Action hook)
    {
        var binds = 0;

        return () =>
        {
            binds++;

            if (binds == 2)
            {
                hook();
            }
        };
    }

    private static int CountOf(SessionScenario scenario, string statementStart) =>
        scenario.Database.Persisted.Count(command =>
            command.Sql.StartsWith(statementStart, StringComparison.Ordinal)
        );

    private static void RegisterHookedOrdersAndLabels(MappingCatalog catalog)
    {
        RegisterHookedOrders(catalog);
        catalog.Add<LabelPersistence, Label, Guid, LabelSnapshot>();
    }

    private static async Task AssertRefusedOnce(List<Exception> refusals)
    {
        await Assert.That(refusals).Count().IsEqualTo(1);
        await Assert.That(refusals[0]).IsTypeOf<InvalidOperationException>();
        await Assert.That(refusals[0].Message).Contains(Writing);
    }

    internal static void RegisterHookedOrders(MappingCatalog catalog)
    {
        SessionScenario.RegisterCustomers(catalog);
        catalog.Add<HookedOrderPersistence, Order, OrderId, OrderSnapshot>();
    }

    private static void Refused(List<Exception> refusals, Action call)
    {
        try
        {
            call();
        }
        catch (Exception exception)
        {
            refusals.Add(exception);
        }
    }
}
