using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>
/// The sample's <see cref="OrderingSession"/> over the fake database (ADR-0023, slice 1): the
/// typed forwarders, and the signature queries, which send what the same criteria written by hand
/// sends.
/// </summary>
public sealed class OrderingSessionTests
{
    private static readonly Guid First = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    private static readonly Guid Buyer = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    private static readonly OrderNumber Number = OrderNumber.From("2026-0001");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetLoadsOnceAndThenAnswersFromTheIdentityMap(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null));

        var loaded = await Get(orders, api, OrderId.From(First));
        var again = await Get(orders, api, OrderId.From(First));

        await Assert.That(loaded).IsNotNull();
        await Assert.That(again).IsSameReferenceAs(loaded);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AContextForwardsToTheSessionItWasGivenAndKeepsOneRepositoryPerAggregate()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var context = new OrderingSession(session);

        await Assert.That(context.Session).IsSameReferenceAs(session);
        await Assert.That(context.Orders.Session).IsSameReferenceAs(session);
        await Assert.That(context.Orders).IsSameReferenceAs(context.Orders);
        await Assert.That(context.Customers).IsSameReferenceAs(context.Customers);
    }

    [Test]
    public async Task TwoContextsOverOneSessionShareItsUnitOfWork()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(First);

        new OrderingSession(session).Orders.Add(order);

        var seen = await new OrderingSession(session).Orders.GetAsync(OrderId.From(First));

        await Assert.That(seen).IsSameReferenceAs(order);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AddDeleteAndFlushAreTheSessions()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var context = new OrderingSession(session);
        var customer = new Customer(CustomerId.From(Buyer), "Ana");

        scenario.Database.ReturnsVersions(7);
        context.Customers.Add(customer);
        await context.FlushAsync();
        context.Customers.Delete(customer);
        context.Flush();

        var written = scenario.Database.Commands.Select(command => command.Sql.Split(' ')[0]);

        await Assert.That(string.Join(",", written)).IsEqualTo("INSERT,DELETE");
    }

    [Test]
    public async Task AQueryOfOneParameterSendsTheCriteriaOfOneEqualityFilter()
    {
        var generated = await Sent(context => context.Orders.WithStatus(OrderStatus.Placed));

        var written = await Sent(context =>
            context
                .Session.Query<Order>()
                .Where(OrderColumns.Status.Eq(OrderStatus.Placed))
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).EndsWith(" FROM \"orders\" WHERE \"status\" = $1");
        await Assert.That(generated.Parameters).IsEqualTo("String:placed");
    }

    [Test]
    public async Task AQueryOfTwoParametersMatchesEachByNameAndFiltersAReferenceByItsKey()
    {
        var customer = CustomerId.From(Buyer);

        var generated = await Sent(context =>
            context.Orders.OfCustomer(OrderStatus.Draft, customer)
        );

        var written = await Sent(context =>
            context
                .Session.Query<Order>()
                .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
                .Where(OrderColumns.CustomerId.Eq(customer))
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);

        await Assert
            .That(generated.Sql)
            .EndsWith(" FROM \"orders\" WHERE \"status\" = $1 AND \"customer_id\" = $2");

        await Assert.That(generated.Parameters).IsEqualTo($"String:draft | Guid:{Buyer}");
    }

    [Test]
    public async Task AQueryWithoutParametersReadsEveryRow()
    {
        var generated = await Sent(context => context.Orders.CountAll(), Count(0));

        var written = await Sent(context => context.Session.Query<Order>().CountAsync(), Count(0));

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).IsEqualTo("SELECT COUNT(*) FROM \"orders\"");
        await Assert.That(generated.Parameters).IsEqualTo("");
    }

    [Test]
    public async Task AQueryFiltersByAComponentMember()
    {
        var currency = CurrencyCode.From("BRL");

        var generated = await Sent(context => context.Orders.AnyIn(currency), Count(0));

        var written = await Sent(
            context =>
                context
                    .Session.Query<Order>()
                    .Where(OrderColumns.TotalCurrency.Eq(currency))
                    .CountAsync(),
            Count(0)
        );

        await Assert.That(generated).IsEqualTo(written);

        await Assert
            .That(generated.Sql)
            .IsEqualTo("SELECT COUNT(*) FROM \"orders\" WHERE \"total_currency\" = $1");
    }

    [Test]
    public async Task AQueryFiltersByAValueObject()
    {
        var generated = await Sent(context => context.Orders.FindByNumber(Number));

        var written = await Sent(context =>
            context.Session.Query<Order>().Where(OrderColumns.Number.Eq(Number)).UniqueResultAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).EndsWith(" FROM \"orders\" WHERE \"number\" = $1");
        await Assert.That(generated.Parameters).IsEqualTo("String:2026-0001");
    }

    [Test]
    public async Task AListIsEveryRowTrackedByTheSession()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRows(
            OrderRows.Columns(First, "placed", null, null),
            [ValuesOf(OrderRows.Columns(Second, "placed", null, null))]
        );

        var placed = await orders.WithStatus(OrderStatus.Placed);

        await Assert
            .That(string.Join(",", placed.Select(order => order.Id.Value)))
            .IsEqualTo($"{First},{Second}");

        await Assert.That(await orders.GetAsync(OrderId.From(Second))).IsSameReferenceAs(placed[1]);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ANullableEntityIsTheRowOrNull()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null));

        var missing = await orders.FindByNumber(Number);
        var found = await orders.FindByNumber(Number);

        await Assert.That(missing).IsNull();
        await Assert.That(found!.Id.Value).IsEqualTo(First);
    }

    [Test]
    public async Task ANullableEntityThatMeetsTwoDistinctRowsThrows()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRows(
            OrderRows.Columns(First, "placed", null, null),
            [ValuesOf(OrderRows.Columns(Second, "placed", null, null))]
        );

        await Assert
            .That(async () => await orders.FindByNumber(Number))
            .Throws<NonUniqueResultException>();
    }

    [Test]
    public async Task ANonNullableEntityIsTheRowAndNoRowThrowsNamingTheMethod()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRow(OrderRows.Columns(First, "placed", null, null));
        scenario.Database.ReturnsNoRow();

        var found = await orders.GetByNumber(Number);

        var failure = await Assert
            .That(async () => await orders.GetByNumber(OrderNumber.From("2026-9999")))
            .Throws<InvalidOperationException>();

        await Assert.That(found.Id.Value).IsEqualTo(First);

        await Assert
            .That(failure!.Message)
            .IsEqualTo(
                "OrderingSession.OrderRepository.GetByNumber found no row, and its return type promises exactly one."
            );
    }

    [Test]
    public async Task ACountIsTheNumberOfRowsAndAnExistenceIsWhetherItIsPositive()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRow(Count(3));
        scenario.Database.ReturnsRow(Count(0));
        scenario.Database.ReturnsRow(Count(2));

        var all = await orders.CountAll();
        var none = await orders.AnyIn(CurrencyCode.From("USD"));
        var some = await orders.AnyIn(CurrencyCode.From("BRL"));

        await Assert.That(all).IsEqualTo(3L);
        await Assert.That(none).IsFalse();
        await Assert.That(some).IsTrue();
    }

    [Test]
    public async Task AQueryFlushesAPendingAddFirst()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;

        scenario.Database.ReturnsRow(Count(1));
        orders.Add(SessionScenario.NewOrder(First));

        var count = await orders.CountAll();

        var statements = scenario.Database.Commands.Select(command => command.Sql.Split(' ')[0]);

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Auto);
        await Assert.That(string.Join(",", statements)).IsEqualTo("INSERT,SELECT");
        await Assert.That(count).IsEqualTo(1L);
    }

    [Test]
    public async Task ACancelledTokenCancelsTheQueryBeforeAnyCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = new OrderingSession(session).Orders;
        using var cancellation = new CancellationTokenSource();

        await cancellation.CancelAsync();

        await Assert
            .That(async () => await orders.WithStatus(OrderStatus.Placed, cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await orders.GetByNumber(Number, cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await orders.AnyIn(CurrencyCode.From("BRL"), cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    private static async ValueTask<Order?> Get(
        OrderingSession.OrderRepository orders,
        SessionApi api,
        OrderId id
    ) => api == SessionApi.Sync ? orders.Get(id) : await orders.GetAsync(id);

    private static (string Name, object? Value)[] Count(long rows) => [("count", rows)];

    private static object?[] ValuesOf((string Name, object? Value)[] columns) =>
        [.. columns.Select(column => column.Value)];

    /// <summary>
    /// The one statement a call sends, over a new session whose database answers with
    /// <paramref name="row"/>, or with no row.
    /// </summary>
    private static async Task<(string Sql, string Parameters)> Sent<TResult>(
        Func<OrderingSession, ValueTask<TResult>> call,
        (string Name, object? Value)[]? row = null
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        if (row is null)
        {
            scenario.Database.ReturnsNoRow();
        }
        else
        {
            scenario.Database.ReturnsRow(row);
        }

        await call(new OrderingSession(session));

        var command = scenario.Database.Commands.Single();

        return (command.Sql, command.ParameterText);
    }
}
