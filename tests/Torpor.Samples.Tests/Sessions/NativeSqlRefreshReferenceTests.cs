using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A full refresh (ADR-0023, Amendment 2) of an entity with a reference (ADR-0022): the row's key
/// replaces the tracked one when it changed, a reference already loaded with the same key keeps its
/// target, and a NULL key empties the reference.
/// </summary>
public sealed class NativeSqlRefreshReferenceTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Ana = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid Bia = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f2");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowWithAnotherKeyReplacesTheTrackedReferenceWithTheNewKeyOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = await Load(scenario, session, api, Ana);

        order.PlaceFor(new Customer(CustomerId.From(Ana), "Ana"));

        scenario.Database.ReturnsRow(Row(Bia));

        _ = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(order.Customer.IsLoaded).IsFalse();
        await Assert.That(order.Customer.Key).IsEqualTo(CustomerId.From(Bia));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowWithTheSameKeyKeepsTheLoadedTarget(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = await Load(scenario, session, api, Ana);
        var customer = new Customer(CustomerId.From(Ana), "Ana");

        order.PlaceFor(customer);

        scenario.Database.ReturnsRow(Row(Ana));

        _ = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(ReferenceEquals(order.Customer.Target, customer)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowWithANullKeyEmptiesTheReference(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = await Load(scenario, session, api, Ana);

        scenario.Database.ReturnsRow(Row(null));

        _ = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(order.Customer.HasValue).IsFalse();
    }

    private static async Task<Order> Load(
        SessionScenario scenario,
        ISession session,
        SessionApi api,
        Guid customer
    )
    {
        scenario.Database.ReturnsRow(Row(customer));

        return (await session.Get<Order, OrderId>(api, OrderId.From(First)))!;
    }

    private static (string Name, object? Value)[] Row(Guid? customer) =>
        OrderRows.Columns(First, "placed", null, null, customer);
}
