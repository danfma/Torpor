using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>AddEntity&lt;T&gt;()</c> over the fake database (ADR-0006, Decisions 6, 8 and 9): the typed
/// query's lifecycle, identity-map reuse, and the staging of entity rows outside an explicit
/// transaction, which leaves no entity tracked when a call fails, whatever the failure. An entity is
/// "not tracked" when adding another instance with its key succeeds, and "tracked" when getting it
/// sends no command.
/// </summary>
public sealed class NativeSqlEntityQueryTests
{
    private const string SelectOrders = "SELECT * FROM orders";

    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Pending = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddEntityTakesTheCommandOverAndTheUntypedQueryIsConsumed(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT * FROM orders");

        var orders = query.AddEntity<Order>();

        await Assert
            .That(() => query.AddEntity<Order>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert
            .That(async () => await query.List<int>(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        scenario.Database.ReturnsRow(Row(First));

        await Assert.That(await orders.List(api)).Count().IsEqualTo(1);

        await Assert
            .That(async () => await orders.List(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddEntityAfterTheExecutionThrows(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"UPDATE orders SET notes = NULL");

        _ = await query.ExecuteUpdate(api);

        await Assert
            .That(() => query.AddEntity<Order>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }

    [Test]
    public async Task AnUnmappedEntityThrowsAtOnceAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1");

        await Assert
            .That(() => query.AddEntity<Unmapped>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("");

        await Assert
            .That(() => query.AddEntity<Order>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ListTracksEveryRowAndADuplicateRowGivesOneInstance(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(Row(First), [Values(Second), Values(First)]);

        var orders = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .List(api);

        await Assert
            .That(string.Join(",", orders.Select(order => order.Id.Value)))
            .IsEqualTo($"{First},{Second},{First}");
        await Assert.That(orders[2]).IsSameReferenceAs(orders[0]);

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(First));

        await Assert.That(tracked).IsSameReferenceAs(orders[0]);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands.Single().Sql).IsEqualTo(SelectOrders);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowOfALoadedEntityReturnsTheLoadedInstanceUnchanged(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(First));

        var first = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);

        first!.Annotate("changed in memory");
        scenario.Database.ReturnsRow(Row(First));

        var again = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(again!.Notes).IsEqualTo("changed in memory");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultReturnsNullForNoRowAndTheEntityForOne(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow([.. Row(First).Select(column => column.Name)]);
        scenario.Database.ReturnsRow(Row(First));

        var none = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);
        var one = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(none).IsNull();
        await Assert.That(one!.Id.Value).IsEqualTo(First);
    }

    /// <summary>NHibernate's <c>UniqueElement</c>: two rows of one entity give that entity.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverRowsOfOneEntityReturnsIt(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(Row(First), [Values(First), Values(First)]);

        var order = await session
            .CreateSQLQuery($"SELECT * FROM orders")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(order!.Id.Value).IsEqualTo(First);
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(First)))
            .IsSameReferenceAs(order);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverTwoNewRowsThrowsAndTracksNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(Row(First), [Values(Second)]);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>()
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();

        AssertNotTracked(session, First, Second);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AConverterErrorOnTheSecondRowTracksNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(Row(First), [Values(Second, status: "bogus")]);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api)
            )
            .Throws<ArgumentOutOfRangeException>();

        AssertNotTracked(session, First);
    }

    [Test]
    public async Task ACancellationWhileRowsArriveTracksNothing()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();

        scenario.Database.ReturnsRows(
            Row(First),
            [Values(Second)],
            cancelsAfterFirstRow: cancellation
        );

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM orders")
                    .AddEntity<Order>()
                    .ListAsync(cancellation.Token)
            )
            .Throws<OperationCanceledException>();

        AssertNotTracked(session, First);
    }

    /// <summary>
    /// An <c>INSERT … RETURNING</c> that fails after its first row: the implicit transaction rolls
    /// back, so the auto-flushed write stays pending, and the row already read is not tracked.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatementFailingAfterARowKeepsTheWritesPendingAndTracksNothing(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRows(Row(First), [Values(Second)], failsAtRow: 2);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"INSERT INTO orders SELECT * FROM staged RETURNING *")
                    .AddEntity<Order>()
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
        await Assert
            .That(scenario.Database.Persisted.Single().Sql)
            .StartsWith("INSERT INTO \"orders\"");
        AssertNotTracked(session, First);
    }

    /// <summary>
    /// A commit of the implicit transaction that fails has an unknown outcome: the session is
    /// discarded, with its staged entities (the tracker-level test shows none was published).
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedImplicitCommitDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRow(Row(First));
        scenario.Database.FailsCommit();

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected commit failure.");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit-failed");

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(First)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    /// <summary>
    /// The success path: the implicit transaction commits, the writes are accepted, and the staged
    /// entities are published, so they are tracked and dirty-checked like loaded ones.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuccessfulCallCommitsAcceptsTheWritesAndPublishesTheEntities(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRow(Row(First));

        var order = (
            await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api)
        ).Single();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(First)))
            .IsSameReferenceAs(order);

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        order.Annotate("changed");
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(scenario.Database.Commands[2].Sql).StartsWith("UPDATE \"orders\"");
    }

    /// <summary>
    /// Inside an explicit transaction rows join the identity map as they are read, as <c>Get</c>
    /// does: a converter error on row 2 leaves row 1 tracked, and the transaction committable.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InsideAnExplicitTransactionRowsJoinTheIdentityMapAsRead(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRows(Row(First), [Values(Second, status: "bogus")]);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api)
            )
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(First)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");

        await transaction.Commit(api);
        await transaction.Close(api);
    }

    /// <summary>
    /// ADR-0006, Decision 6: the typed query's asynchronous methods throw their usage errors from
    /// the call, and a token cancelled at the call returns a cancelled task without spending it.
    /// </summary>
    [Test]
    public async Task AsyncUsageErrorsThrowFromTheCallAndACancelledTokenLeavesTheQueryUsable()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();
        var spent = session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>();
        var waiting = session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>();

        scenario.Database.ReturnsRow(Row(First));
        await spent.ListAsync();
        await cancelled.CancelAsync();

        await Assert
            .That(ThrownByCall(() => spent.ListAsync()))
            .IsTypeOf<InvalidOperationException>();
        await Assert
            .That(ThrownByCall(() => spent.UniqueResultAsync()))
            .IsTypeOf<InvalidOperationException>();

        var list = waiting.ListAsync(cancelled.Token);
        var unique = waiting.UniqueResultAsync(cancelled.Token);

        await Assert.That(list.IsCanceled).IsTrue();
        await Assert.That(unique.IsCanceled).IsTrue();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);

        scenario.Database.ReturnsRow(Row(First));

        await Assert
            .That(await waiting.UniqueResultAsync())
            .IsSameReferenceAs((await session.GetAsync<Order, OrderId>(OrderId.From(First)))!);
    }

    [Test]
    public async Task ADisposedSessionsTypedQueryThrowsFromTheCallAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var orders = session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>();

        await session.DisposeAsync();

        await Assert
            .That(ThrownByCall(() => orders.ListAsync()))
            .IsTypeOf<ObjectDisposedException>();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }

    private static (string Name, object? Value)[] Row(Guid id) =>
        OrderRows.Columns(id, "placed", null, null);

    private static object?[] Values(Guid id, string status = "placed") =>
        [.. OrderRows.Columns(id, status, null, null).Select(column => column.Value)];

    /// <summary>Adds another instance with each key, which throws if a query tracked one.</summary>
    private static void AssertNotTracked(ISession session, params Guid[] ids)
    {
        foreach (var id in ids)
        {
            session.Add(SessionScenario.NewOrder(id));
        }
    }

    private static Exception? ThrownByCall<T>(Func<ValueTask<T>> call)
    {
        try
        {
            _ = call().AsTask();

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>A class no mapping registers.</summary>
    private sealed class Unmapped;
}
