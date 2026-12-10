using System;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// What a force does to the session when it fails after its statement started (ADR-0020,
/// Amendment 4): whatever the failure, the statement may have written, so an owned transaction is
/// rollback-only and a supplied session is discarded, and the entity keeps its version. A usage
/// error before the statement is not one of them.
/// </summary>
public sealed class ForcedVersionFailureTests
{
    private const string RollbackOnly =
        "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it.";

    private const uint Loaded = 4_000_000_000;

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACounterWriteWhoseRowCountIsNotReportedFailsAnOwnedTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        scenario.Database.AffectsRows(-1);

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await Assert.That(order.Version).IsEqualTo(3);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACounterWriteWhoseRowCountIsNotReportedDiscardsASuppliedSession(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        scenario.Database.AffectsRows(-1);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await Assert.That(order.Version).IsEqualTo(3);
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminWriteThatReturnsNoColumnFailsAnOwnedTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow());

        var board = (await session.Get<Board, Guid>(api, Id))!;

        scenario.Database.ReturnedFieldCount = 0;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await session.Lock(api, board, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert.That(board.RowVersion).IsEqualTo(Loaded);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminWriteThatReturnsNoColumnDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(BoardRow());

        var board = (await session.Get<Board, Guid>(api, Id))!;

        scenario.Database.ReturnedFieldCount = 0;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await session.Lock(api, board, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await Assert.That(board.RowVersion).IsEqualTo(Loaded);
        await AssertDiscarded(session, api);
    }

    /// <summary>A refusal before the statement is a usage error: the transaction stays usable.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefusalBeforeTheStatementLeavesTheTransactionUsable(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force)
            )
            .Throws<InvalidOperationException>();

        await transaction.Commit(api);
    }

    /// <summary>
    /// A token cancelled while the statement is prepared fails before anything is sent, outside the
    /// driver call: the transaction is not told, and the session goes on (ADR-0006, Decision 10).
    /// </summary>
    [Test]
    public async Task ACancellationDuringPreparationLeavesAnOwnedTransactionUsable()
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.GetAsync<Order, OrderId>(OrderId.From(Id)))!;

        await CancelledWhilePrepared(session, order);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(order.Version).IsEqualTo(3);

        await session.LockAsync(order, LockMode.Force);

        await Assert.That(order.Version).IsEqualTo(4);

        await transaction.CommitAsync();
    }

    [Test]
    public async Task ACancellationDuringPreparationLeavesASuppliedSessionUsable()
    {
        var scenario = new SessionScenario(SessionDeleteReentrancyTests.RegisterHookedOrders);
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.GetAsync<Order, OrderId>(OrderId.From(Id)))!;

        await CancelledWhilePrepared(session, order);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(order.Version).IsEqualTo(3);

        await session.LockAsync(order, LockMode.Force);

        await Assert.That(order.Version).IsEqualTo(4);
    }

    private static async Task CancelledWhilePrepared(ISession session, Order order)
    {
        using var source = new CancellationTokenSource();

        HookedOrderPersistence.DuringBindUpdate = source.Cancel;

        try
        {
            await Assert
                .That(async () => await session.LockAsync(order, LockMode.Force, source.Token))
                .Throws<OperationCanceledException>();
        }
        finally
        {
            HookedOrderPersistence.DuringBindUpdate = null;
        }
    }

    private static async Task AssertDiscarded(ISession session, SessionApi api) =>
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

    private static SessionScenario Scenario() =>
        new(catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private static (string Name, object? Value)[] BoardRow() =>
        [("id", Id), ("title", "Roadmap"), ("xmin", Loaded)];
}
