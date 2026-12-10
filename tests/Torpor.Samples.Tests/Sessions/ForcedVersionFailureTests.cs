using System;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sql.Binding;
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
            .WithMessageContaining("returned no readable generated version");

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
            .WithMessageContaining("returned no readable generated version");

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
    /// The counter's statement is executed, the <c>xmin</c> one read, and each has its own last
    /// token check.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACancellationDuringPreparationLeavesAnOwnedTransactionUsable(bool generated)
    {
        var binder = new CancellingBinder();
        var scenario = Scenario(binder);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();
        var forced = await Load(scenario, session, SessionApi.Async, generated);

        await CancelledWhilePrepared(binder, forced);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(forced.VersionIsUnchanged()).IsTrue();

        scenario.Database.ReturnsVersions(Loaded + 1);
        await forced.Force(SessionApi.Async);

        await Assert.That(forced.VersionIsUnchanged()).IsFalse();

        await transaction.CommitAsync();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACancellationDuringPreparationLeavesASuppliedSessionUsable(bool generated)
    {
        var binder = new CancellingBinder();
        var scenario = Scenario(binder);
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        var forced = await Load(scenario, session, SessionApi.Async, generated);

        await CancelledWhilePrepared(binder, forced);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(forced.VersionIsUnchanged()).IsTrue();

        scenario.Database.ReturnsVersions(Loaded + 1);
        await forced.Force(SessionApi.Async);

        await Assert.That(forced.VersionIsUnchanged()).IsFalse();
    }

    private static async Task CancelledWhilePrepared(CancellingBinder binder, LoadedEntity forced)
    {
        using var source = new CancellationTokenSource();

        binder.Source = source;

        try
        {
            await Assert
                .That(async () => await forced.ForceWith(source.Token))
                .Throws<OperationCanceledException>();
        }
        finally
        {
            binder.Source = null;
        }
    }

    /// <summary>
    /// The statement ran and its command then failed to dispose: it may have written, so the
    /// transaction is told, though no driver call failed and no outcome was taken.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task ACommandThatFailsToDisposeAfterTheUpdateFailsAnOwnedTransaction(
        SessionApi api,
        bool generated
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var forced = await Load(scenario, session, api, generated);

        scenario.Database.FailsStatementDispose();

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected statement dispose failure");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task ACommandThatFailsToDisposeAfterTheUpdateDiscardsASuppliedSession(
        SessionApi api,
        bool generated
    )
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        var forced = await Load(scenario, session, api, generated);

        scenario.Database.FailsStatementDispose();

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected statement dispose failure");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();
        await AssertDiscarded(session, api);
    }

    /// <summary>The materializer cannot read the column (another type): the statement ran, so the transaction is told.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminColumnOfAnotherTypeFailsAnOwnedTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var forced = await Load(scenario, session, api, generated: true);

        scenario.Database.ReturnedColumnIsText = true;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no readable generated version");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminColumnOfAnotherTypeDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        var forced = await Load(scenario, session, api, generated: true);

        scenario.Database.ReturnedColumnIsText = true;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no readable generated version");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();
        await AssertDiscarded(session, api);
    }

    /// <summary>A row whose version is a database null matched but the provider broke its contract: unreadable, not stale.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminNullIsUnreadableAndFailsAnOwnedTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var forced = await Load(scenario, session, api, generated: true);

        scenario.Database.ReturnedValueIsNull = true;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no readable generated version");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminNullIsUnreadableAndDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        var forced = await Load(scenario, session, api, generated: true);

        scenario.Database.ReturnedValueIsNull = true;
        scenario.Database.ReturnsVersions(Loaded + 1);

        await Assert
            .That(async () => await forced.Force(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no readable generated version");

        await Assert.That(forced.VersionIsUnchanged()).IsTrue();
        await AssertDiscarded(session, api);
    }

    /// <summary>Loads an order (a counter) or a board (<c>xmin</c>) the test then forces.</summary>
    private static async Task<LoadedEntity> Load(
        SessionScenario scenario,
        ISession session,
        SessionApi api,
        bool generated
    )
    {
        if (generated)
        {
            scenario.Database.ReturnsRow(BoardRow());

            var board = (await session.Get<Board, Guid>(api, Id))!;

            return new LoadedEntity(
                forceApi => session.Lock(forceApi, board, LockMode.Force).AsTask(),
                token => session.LockAsync(board, LockMode.Force, token).AsTask(),
                () => board.RowVersion == Loaded
            );
        }

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        return new LoadedEntity(
            forceApi => session.Lock(forceApi, order, LockMode.Force).AsTask(),
            token => session.LockAsync(order, LockMode.Force, token).AsTask(),
            () => order.Version == 3
        );
    }

    private static async Task AssertDiscarded(ISession session, SessionApi api) =>
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

    private static SessionScenario Scenario(IParameterBinder? binder = null) =>
        new(
            catalog =>
            {
                SessionScenario.RegisterOrdersAndLabels(catalog);
                catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
                catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
            },
            binder: binder
        );

    private static (string Name, object? Value)[] BoardRow() =>
        [("id", Id), ("title", "Roadmap"), ("xmin", Loaded)];

    /// <summary>An entity the test loaded, how to force it and whether its version is still the loaded one.</summary>
    private sealed class LoadedEntity(
        Func<SessionApi, Task> force,
        Func<CancellationToken, Task> forceWith,
        Func<bool> versionIsUnchanged
    )
    {
        public Task Force(SessionApi api) => force(api);

        public Task ForceWith(CancellationToken cancellationToken) => forceWith(cancellationToken);

        public bool VersionIsUnchanged() => versionIsUnchanged();
    }
}
