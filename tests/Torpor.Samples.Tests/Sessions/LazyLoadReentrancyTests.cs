using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A converter that reads an unloaded <c>LazyRef.Value</c> while a flush writes or a get hydrates
/// (ADR-0008, Decision 3): the lazy load is a <c>Get</c> miss, so the session's
/// <c>OpenReaderGuard</c> refuses it before any I/O with its own clear
/// <see cref="InvalidOperationException"/>, and a converter that catches the refusal leaves the
/// outer call untouched.
/// </summary>
public sealed class LazyLoadReentrancyTests
{
    private const string Executing = "still executing";

    private static readonly Guid Loaded = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid Pending = Guid.Parse("5f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid Hydrating = Guid.Parse("4f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid CustomerGuid = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALazyLoadFromAConverterWhileAFlushWritesIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Loaded, "draft", null, null, CustomerGuid));

        var unloaded = (await session.Get<Order, OrderId>(api, OrderId.From(Loaded)))!;

        session.Add(SessionScenario.NewOrder(Pending));
        HookedOrderPersistence.DuringBindInsert = () => Refused(refusals, () => unloaded.Customer);

        try
        {
            await session.Flush(api);
        }
        finally
        {
            HookedOrderPersistence.DuringBindInsert = null;
        }

        await AssertRefusedOnce(refusals);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted[^1].Sql).StartsWith("INSERT INTO");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALazyLoadFromAConverterWhileAGetHydratesIsRefusedBeforeAnySql(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Loaded, "draft", null, null, CustomerGuid));

        var unloaded = (await session.Get<Order, OrderId>(api, OrderId.From(Loaded)))!;

        scenario.Database.ReturnsRow(OrderRows.Columns(Hydrating, "draft", null, null));
        HookedOrderPersistence.DuringHydrate = () => Refused(refusals, () => unloaded.Customer);

        Order? hydrated;

        try
        {
            hydrated = await session.Get<Order, OrderId>(api, OrderId.From(Hydrating));
        }
        finally
        {
            HookedOrderPersistence.DuringHydrate = null;
        }

        await AssertRefusedOnce(refusals);
        await Assert.That(hydrated).IsNotNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    private static async Task AssertRefusedOnce(List<Exception> refusals)
    {
        await Assert.That(refusals).Count().IsEqualTo(1);
        await Assert.That(refusals[0]).IsTypeOf<InvalidOperationException>();
        await Assert.That(refusals[0].Message).Contains(Executing);
    }

    private static void RegisterHookedOrders(MappingCatalog catalog)
    {
        SessionScenario.RegisterCustomers(catalog);
        catalog.Add<HookedOrderPersistence, Order, OrderId, OrderSnapshot>();
    }

    private static void Refused(List<Exception> refusals, Func<object?> call)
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
