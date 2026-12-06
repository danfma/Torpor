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
/// An entity query against the session's transactions and flush modes (ADR-0006, Decisions 9 and
/// 10): driver failures inside the user's transaction make it rollback-only and client-side ones
/// leave it committable; staging and flushing follow the transaction at execution, not at
/// <c>AddEntity</c>; and every failure outside a transaction rolls the implicit one back and
/// closes the staging set.
/// </summary>
public sealed class NativeSqlEntityTransactionTests
{
    private const string RollbackOnly = "rollback-only";

    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid Pending = Guid.Parse("00000000-0000-0000-0000-0000000000ff");

    public enum DriverFailure
    {
        Execute,
        Read,
        ReaderDispose,
    }

    [Test]
    [MatrixDataSource]
    public async Task ADriverFailureInsideTheUsersTransactionMakesItRollbackOnly(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(DriverFailure.Execute, DriverFailure.Read, DriverFailure.ReaderDispose)]
            DriverFailure failure
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        Script(scenario.Database, failure);

        await Assert
            .That(async () => await Orders(session).List(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected");

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);

        await transaction.Close(api);
    }

    [Test]
    public async Task ACancellationWhileRowsArriveInsideTheUsersTransactionMakesItRollbackOnly()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();
        var transaction = await session.BeginTransactionAsync();

        scenario.Database.ReturnsRows(
            Row(First),
            [Values(Second)],
            cancelsAfterFirstRow: cancellation
        );

        await Assert
            .That(async () => await Orders(session).ListAsync(cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await transaction.CommitAsync())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(RollbackOnly);

        await transaction.DisposeAsync();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AClientSideFailureInsideTheUsersTransactionLeavesItCommittable(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRows(Row(First), [Values(Second)]);
        scenario.Database.ReturnsNoRow(["id", "number"]);

        await Assert
            .That(async () => await Orders(session).UniqueResult(api))
            .Throws<NonUniqueResultException>();

        await Assert
            .That(async () => await Orders(session).List(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("status");

        await transaction.Commit(api);
        await transaction.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    /// <summary>
    /// A transaction begun after <c>AddEntity</c> decides at execution: the pending write is flushed
    /// into it, nothing commits implicitly, and rows join the identity map as read (row 1 stays
    /// tracked when row 2 fails).
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATransactionBegunAfterAddEntityJoinsTheRowsAndTheFlushAtExecution(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var orders = Orders(session);

        session.Add(SessionScenario.NewOrder(Pending));

        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRows(Row(First), [Values(Second, status: "bogus")]);

        await Assert.That(async () => await orders.List(api)).Throws<ArgumentOutOfRangeException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");
        await Assert
            .That(scenario.Database.Commands.All(command => command.InTransaction))
            .IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(First)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");

        await transaction.Commit(api);
        await transaction.Close(api);
    }

    /// <summary>A transaction committed after <c>AddEntity</c> leaves the call to stage: a failure tracks nothing.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATransactionEndedAfterAddEntityStagesTheRowsAtExecution(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var orders = Orders(session);

        await transaction.Commit(api);
        await transaction.Close(api);
        scenario.Database.ReturnsRows(Row(First), [Values(Second, status: "bogus")]);

        await Assert.That(async () => await orders.List(api)).Throws<ArgumentOutOfRangeException>();

        session.Add(SessionScenario.NewOrder(First));
    }

    /// <summary>
    /// Under <c>Commit</c> and <c>Manual</c> nothing is flushed before the query, which runs alone in
    /// autocommit; its rows are still staged, so a failure tracks nothing and a success tracks them,
    /// and the pending write stays pending.
    /// </summary>
    [Test]
    [MatrixDataSource]
    public async Task UnderCommitAndManualTheQueryStagesWithoutFlushing(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(FlushMode.Commit, FlushMode.Manual)] FlushMode mode
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.FlushMode = mode;
        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRows(Row(First), [Values(Second, status: "bogus")]);
        scenario.Database.ReturnsRow(Row(Second));

        await Assert
            .That(async () => await Orders(session).List(api))
            .Throws<ArgumentOutOfRangeException>();

        session.Add(SessionScenario.NewOrder(First));

        var order = (await Orders(session).List(api)).Single();

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Second)))
            .IsSameReferenceAs(order);
        await Assert.That(scenario.Database.Events).IsEqualTo("open");
        await Assert
            .That(scenario.Database.Commands.All(command => command.Sql == "SELECT * FROM orders"))
            .IsTrue();

        await session.Flush(api);

        await Assert
            .That(
                scenario.Database.Persisted.Count(command =>
                    command.Sql.StartsWith("INSERT", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(2);
    }

    /// <summary>
    /// A reader close that fails after the rows were staged (a later statement's error surfacing
    /// there): the set is dropped, the implicit transaction rolls back and the write stays pending.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReaderCloseFailureAfterStagingDropsTheSetAndRollsBack(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsRow(Row(First), ReaderFailure.Dispose);

        await Assert
            .That(async () => await Orders(session).List(api))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected reader dispose failure.");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
        session.Add(SessionScenario.NewOrder(First));
    }

    /// <summary>
    /// After a missing-column failure the implicit transaction rolled back and the staging set is
    /// closed: the next query flushes the write again and runs, staging and publishing normally.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AfterAMissingColumnTheNextQueryRunsWithTheSetClosedAndTheWriteStillPending(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Pending));
        scenario.Database.ReturnsNoRow(["id", "number"]);
        scenario.Database.ReturnsRow(Row(First));

        await Assert
            .That(async () => await Orders(session).List(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("status");

        var order = (await Orders(session).List(api)).Single();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,begin,commit");
        await Assert
            .That(
                scenario.Database.Persisted.Count(command =>
                    command.Sql.StartsWith("INSERT", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(1);
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(First)))
            .IsSameReferenceAs(order);
    }

    private static ISQLQuery<Order> Orders(ISession session) =>
        session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>();

    private static void Script(Fakes.FakeDatabase database, DriverFailure failure)
    {
        switch (failure)
        {
            case DriverFailure.Execute:
                database.FailsCommand();
                database.ReturnsRow(Row(First));

                break;
            case DriverFailure.Read:
                database.ReturnsRows(Row(First), [Values(Second)], failsAtRow: 2);

                break;
            default:
                database.ReturnsRow(Row(First), ReaderFailure.Dispose);

                break;
        }
    }

    private static (string Name, object? Value)[] Row(Guid id) =>
        OrderRows.Columns(id, "placed", null, null);

    private static object?[] Values(Guid id, string status = "placed") =>
        [.. OrderRows.Columns(id, status, null, null).Select(column => column.Value)];
}
