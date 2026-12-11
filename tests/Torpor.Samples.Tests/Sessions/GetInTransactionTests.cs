using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0006, Decision 10, for <c>Get</c>: an exception that escapes a driver I/O call inside the
/// user's transaction makes it rollback-only, whatever its type; a failure before any I/O, or one
/// of Torpor's own after the row arrived, leaves it committable.
/// </summary>
public sealed class GetInTransactionTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADriverErrorExecutingTheQueryMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.FailsCommand(
            failure: new FakeDbException("current transaction is aborted", "25P02")
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<FakeDbException>();

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACancellationDuringTheQueryMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        // As Npgsql reports a server cancellation (57014), which aborts the PostgreSQL transaction.
        scenario.Database.FailsCommand(
            failure: new OperationCanceledException("canceling statement")
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<OperationCanceledException>();

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADriverErrorReadingTheRowMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(
            OrderRows.Columns(Id, "placed", null, null),
            ReaderFailure.Read
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected read failure");

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADriverErrorClosingTheReaderMakesTheTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(
            OrderRows.Columns(Id, "placed", null, null),
            ReaderFailure.Dispose
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected reader dispose failure");

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACloseFailureAfterAReadFailureKeepsTheReadFailure(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(
            OrderRows.Columns(Id, "placed", null, null),
            ReaderFailure.ReadAndDispose
        );

        // The read failed first: the close failure that follows must not replace it.
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACloseFailureAfterAHydrationErrorKeepsTheHydrationErrorAndMakesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        // The converter fails on the client; closing the reader then fails in the driver, which is
        // what makes the transaction rollback-only.
        scenario.Database.ReturnsRow(
            OrderRows.Columns(Id, "no-such-status", null, null),
            ReaderFailure.Dispose
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("which is not a member of Ordering.Domain.Orders.OrderStatus");

        await AssertRollbackOnly(scenario, transaction, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACloseFailureOutsideATransactionPropagatesAndLeavesTheSessionUsable(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(Id, "placed", null, null),
            ReaderFailure.Dispose
        );

        // Nothing failed before the close, so its failure is the call's: it may be a server error.
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected reader dispose failure.");

        // The row was read before the close failed: its entity stays tracked (ISession.Get).
        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(tracked).IsNotNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        var other = Guid.NewGuid();

        scenario.Database.ReturnsRow(OrderRows.Columns(other, "placed", null, null));

        await Assert.That(await session.Get<Order, OrderId>(api, OrderId.From(other))).IsNotNull();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AHydrationErrorLeavesTheTransactionCommittable(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        // The converter rejects the row after it arrived: the database transaction is untouched.
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "no-such-status", null, null));

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("which is not a member of Ordering.Domain.Orders.OrderStatus");

        await transaction.Commit(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWrongValueTypeFromATypedGetterLeavesTheTransactionCommittable(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        // GetInt32 on a text value fails on the client (InvalidCastException), after the row arrived.
        scenario.Database.ReturnsRow([
            .. OrderRows.Columns(Id, "placed", null, null).Select(WithTextVersion),
        ]);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidCastException>();

        await transaction.Commit(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADriverErrorOutsideATransactionLeavesTheSessionUsable(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.FailsCommand(
            failure: new FakeDbException("canceling statement", "57014")
        );

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<FakeDbException>();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(order).IsNotNull();
        await Assert.That(scenario.Database.Events).IsEqualTo("open");
    }

    [Test]
    public async Task ACancelledTokenBeforeAnyIoLeavesTheTransactionCommittable()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.BeginTransactionAsync();
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        await Assert
            .That(async () =>
                await session.GetAsync<Order, OrderId>(OrderId.From(Id), cancelled.Token)
            )
            .Throws<OperationCanceledException>();

        await transaction.CommitAsync();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(0);
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
    }

    private static (string Name, object? Value) WithTextVersion(
        (string Name, object? Value) column
    ) => column.Name == "version" ? (column.Name, "three") : column;

    private static async Task AssertRollbackOnly(
        SessionScenario scenario,
        ISessionTransaction transaction,
        SessionApi api
    )
    {
        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it."
            );

        await transaction.Rollback(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
    }
}
