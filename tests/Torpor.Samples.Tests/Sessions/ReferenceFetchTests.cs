using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A query's <c>Fetch</c> and <c>Get(id, association)</c> of a reference (ADR-0022, Decision 4): the
/// parents, then one statement for the targets of the returned parents, written into the fields once
/// the call's staging was published. A failed fetch writes no field and tracks nothing.
/// </summary>
public sealed class ReferenceFetchTests
{
    private const string SelectCustomer =
        "SELECT \"id\", \"name\", \"xmin\" FROM \"customers\" WHERE \"id\" = $1";

    private const string SelectCustomers =
        "SELECT \"id\", \"name\", \"xmin\" FROM \"customers\" WHERE \"id\" = ANY($1)";

    private static readonly Guid FirstOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid SecondOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f2");
    private static readonly Guid Ana = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid Bia = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f2");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACriteriaFetchRunsTheParentsThenOneStatementAndLoadsEveryReference(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRows(OrderRow(FirstOrder, Ana), [OrderValues(SecondOrder, Bia)]);
        scenario.Database.ReturnsRows(
            CustomerRow(Ana, "Ana"),
            [
                [Bia, "Bia", 18u],
            ]
        );

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Order>()
            .OrderBy(OrderColumns.Number)
            .Take(20)
            .Fetch(OrderAssociations.Customer);

        var orders = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectCustomers);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid[]:{Ana},{Bia}");
        await Assert.That(orders.All(order => order.Customer.IsLoaded)).IsTrue();
        await Assert.That(orders[0].Customer.Target.Name).IsEqualTo("Ana");
        await Assert.That(orders[1].Customer.Target.Name).IsEqualTo("Bia");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFetchOfATrackedTargetSendsNoSecondStatement(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        scenario.Database.ReturnsRow(OrderRow(FirstOrder, Ana));

        await using var session = scenario.Factory.OpenSession();
        var tracked = (await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana)))!;

        var query = session.Query<Order>().Fetch(OrderAssociations.Customer);
        var orders = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(ReferenceEquals(orders[0].Customer.Target, tracked)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetWithAFetchRunsTwoStatementsAndLoadsTheReference(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRow(FirstOrder, Ana));
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await using var session = scenario.Factory.OpenSession();

        var order = (await session.Get(api, OrderId.From(FirstOrder), OrderAssociations.Customer))!;

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectCustomer);
        await Assert.That(order.Customer.Target.Name).IsEqualTo("Ana");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetWithAFetchOfATrackedOrderInitializesItsReference(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRow(FirstOrder, Ana));
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await using var session = scenario.Factory.OpenSession();
        var tracked = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        var order = (await session.Get(api, OrderId.From(FirstOrder), OrderAssociations.Customer))!;

        await Assert.That(ReferenceEquals(order, tracked)).IsTrue();
        await Assert.That(order.Customer.IsLoaded).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADanglingKeyFailsTheCallWritesNoFieldAndTracksNothing(SessionApi api)
    {
        var scenario = new SessionScenario();

        // Ana's order is tracked before the call, with a key-only reference.
        scenario.Database.ReturnsRow(OrderRow(FirstOrder, Ana));
        scenario.Database.ReturnsRows(OrderRow(FirstOrder, Ana), [OrderValues(SecondOrder, Bia)]);

        // Only Ana's row comes back: Bia dangles.
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await using var session = scenario.Factory.OpenSession();
        var tracked = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        var query = session
            .Query<Order>()
            .OrderBy(OrderColumns.Number)
            .Fetch(OrderAssociations.Customer);

        await Assert
            .That(async () => _ = api == SessionApi.Async ? await query.ListAsync() : query.List())
            .Throws<ObjectNotFoundException>()
            .WithMessageContaining(Bia.ToString());

        // No field was written, and the second order and Ana's row were not published.
        await Assert.That(tracked.Customer.IsLoaded).IsFalse();

        scenario.Database.ReturnsRow(OrderRow(SecondOrder, Bia));
        _ = await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder));

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(4);
    }

    private static (string Name, object? Value)[] OrderRow(Guid id, Guid customer) =>
        OrderRows.Columns(id, "draft", null, null, customer);

    private static object?[] OrderValues(Guid id, Guid customer) =>
        [id, "2026-0001", "draft", null, null, 3, 10.5m, "brl", customer];

    private static (string Name, object? Value)[] CustomerRow(Guid id, string name) =>
        [("id", id), ("name", name), ("xmin", 17u)];
}
