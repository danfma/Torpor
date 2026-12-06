using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A converter that calls back into the session while an entity query reads its rows (ADR-0006,
/// Decisions 9 and 11): the session's <c>OpenReaderGuard</c> refuses a nested statement, a
/// <c>Get</c> miss, a flush, and beginning, committing or rolling back a transaction, before any
/// I/O. A converter that catches the refusal leaves the outer call untouched, with its implicit
/// transaction intact; one that does not makes the outer call fail cleanly. Nothing is committed
/// silently.
/// </summary>
public sealed class NativeSqlEntityReentrancyTests
{
    private const string Reading = "still being read";

    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Pending = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NestedCallsAConverterCatchesLeaveTheOuterCallAndItsTransactionIntact(
        SessionApi api
    )
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var refusals = new List<Exception>();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRows(Row(First), [Values(Second)]);

        HookedOrderPersistence.DuringHydrate = () =>
        {
            Refused(refusals, () => session.CreateSQLQuery($"SELECT 1").UniqueResult<int>());
            Refused(refusals, () =>
                session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List()
            );
            Refused(refusals, () => session.Get<Order, OrderId>(OrderId.From(Guid.NewGuid())));
            Refused(refusals, session.Flush);
            Refused(refusals, () => session.BeginTransaction());
        };

        var orders = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .List(api);

        HookedOrderPersistence.DuringHydrate = null;

        await Assert.That(orders).Count().IsEqualTo(2);
        await Assert.That(refusals).Count().IsEqualTo(10);
        await Assert
            .That(
                refusals.All(refusal =>
                    refusal is InvalidOperationException && refusal.Message.Contains(Reading)
                )
            )
            .IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(First)))
            .IsSameReferenceAs(orders[0]);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANestedFlushThatIsNotCaughtFailsTheOuterCallCleanly(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRow(Row(First));
        HookedOrderPersistence.DuringHydrate = session.Flush;

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Reading);

        HookedOrderPersistence.DuringHydrate = null;

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        session.Add(SessionScenario.NewOrder(First));
        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
    }

    /// <summary>
    /// Inside the user's transaction, a converter cannot commit or roll it back while rows are read,
    /// nor run a nested query in it; the transaction stays active and commits afterwards.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANestedCommitOrRollbackOfTheUsersTransactionIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario(RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var refusals = new List<Exception>();

        scenario.Database.ReturnsRow(Row(First));

        HookedOrderPersistence.DuringHydrate = () =>
        {
            Refused(refusals, transaction.Commit);
            Refused(refusals, transaction.Rollback);
            Refused(refusals, () =>
                session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List()
            );
        };

        var order = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);

        HookedOrderPersistence.DuringHydrate = null;

        await Assert.That(refusals).Count().IsEqualTo(3);
        await Assert.That(refusals.All(refusal => refusal.Message.Contains(Reading))).IsTrue();

        order!.Annotate("committed after the read");
        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Persisted[^1].Sql).StartsWith("UPDATE \"orders\"");
    }

    private static void RegisterHookedOrders(MappingCatalog catalog) =>
        catalog.Add<HookedOrderPersistence, Order, OrderId, OrderSnapshot>();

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

    private static (string Name, object? Value)[] Row(Guid id) =>
        OrderRows.Columns(id, "placed", null, null);

    private static object?[] Values(Guid id) =>
        [.. OrderRows.Columns(id, "placed", null, null).Select(column => column.Value)];
}
