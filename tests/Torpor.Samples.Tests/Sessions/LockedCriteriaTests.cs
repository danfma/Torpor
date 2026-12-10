using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// A criteria with a lock mode over the fake database (ADR-0020, Decision 5): the clause after the
/// paging, the transaction it needs when it runs, the version check of rows already tracked, and
/// what the lock leaves alone (<c>Count</c>, a fetch). An order has a counter version (its rows
/// load with version 3 unless told); a board has <c>xmin</c> and cards to fetch.
/// </summary>
public sealed class LockedCriteriaTests
{
    private const string SelectOrders =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" FROM \"orders\"";

    private const string Page = " ORDER BY \"id\" ASC LIMIT $1 OFFSET $2";

    private const string SelectBoards = "SELECT \"id\", \"title\", \"xmin\" FROM \"boards\"";

    private const uint BoardVersion = 4_000_000_000;

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid CardId = Guid.Parse("8f9619ff-8b86-d011-b42d-00c04fc964ff");

    private static readonly LockMode[] EveryMode =
    [
        LockMode.None,
        LockMode.Upgrade,
        LockMode.UpgradeNoWait,
        LockMode.UpgradeNoKey,
    ];

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task TheClauseOfEachModeFollowsThePaging(SessionApi api, LockMode lockMode)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var orders = await List(Paged(session).SetLockMode(lockMode), api);
        var select = scenario.Database.Commands.Single();

        await Assert.That(orders).Count().IsEqualTo(1);
        await Assert.That(select.Sql).IsEqualTo(SelectOrders + Page + ClauseOf(lockMode));
        await Assert.That(select.ParameterText).IsEqualTo("Int32:2 | Int32:1");
    }

    /// <summary>Each definition renders its own text: a text cached for one lock is never served to another.</summary>
    [Test]
    public async Task DefinitionsThatDifferOnlyByTheLockRenderDifferentTexts()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();
        var unlocked = Paged(session);
        var texts = new List<string>();

        // Twice over, so every text is rendered while another mode's is already cached.
        foreach (var lockMode in EveryMode.Concat(EveryMode))
        {
            scenario.Database.ReturnsNoRow();
            await unlocked.SetLockMode(lockMode).ListAsync();
            texts.Add(scenario.Database.Commands[^1].Sql);
        }

        for (var first = 0; first < EveryMode.Length; first++)
        {
            await Assert.That(texts[first + EveryMode.Length]).IsEqualTo(texts[first]);

            for (var second = first + 1; second < EveryMode.Length; second++)
            {
                await Assert.That(texts[first]).IsNotEqualTo(texts[second]);
            }
        }

        await Assert.That(texts[0]).IsEqualTo(SelectOrders + Page);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryModifierAfterTheLockKeepsIt(SessionApi api)
    {
        var scenario = BoardScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var locked = session.Query<Board>().SetLockMode(LockMode.Upgrade);

        ICriteria<Board>[] modified =
        [
            locked.Take(2),
            locked.Skip(1),
            locked.OrderBy(BoardColumns.Title),
            locked.OrderBy(BoardColumns.Title.Desc()),
            locked.Where(BoardColumns.Title.Eq("Roadmap")),
            locked.Fetch(BoardAssociations.Cards),
        ];

        foreach (var criteria in modified)
        {
            scenario.Database.ReturnsNoRow();
            await List(criteria, api);

            await Assert.That(scenario.Database.Commands[^1].Sql).EndsWith(" FOR UPDATE");
            await Assert.That(scenario.Database.Commands[^1].Sql).StartsWith(SelectBoards);
        }

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(modified.Length);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheLastLockModeWinsAndNoneTakesTheLockAway(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var locked = session.Query<Order>().SetLockMode(LockMode.Upgrade);

        scenario.Database.ReturnsNoRow();
        await List(locked.SetLockMode(LockMode.UpgradeNoKey), api);
        scenario.Database.ReturnsNoRow();
        await List(locked.SetLockMode(LockMode.None), api);
        scenario.Database.ReturnsNoRow();
        await List(locked, api);

        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(SelectOrders + " FOR NO KEY UPDATE");

        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectOrders);

        await Assert
            .That(scenario.Database.Commands[2].Sql)
            .IsEqualTo(SelectOrders + " FOR UPDATE");
    }

    /// <summary>A criteria whose lock was taken away is the plain one: it runs without a transaction.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACriteriaWhoseLockWasTakenAwayNeedsNoTransaction(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        var plain = session.Query<Order>().SetLockMode(LockMode.Upgrade).SetLockMode(LockMode.None);

        scenario.Database.ReturnsNoRow();
        await List(plain, api);
        scenario.Database.ReturnsNoRow();
        await List(session.Query<Order>().SetLockMode(LockMode.None), api);

        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(SelectOrders);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectOrders);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedCriteriaWithoutATransactionIsRefusedBeforeAnyCommandAndItsCountRuns(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var locked = session.Query<Order>().SetLockMode(LockMode.Upgrade);

        await Assert
            .That(async () => await List(locked, api))
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert
            .That(async () => await Unique(locked, api))
            .Throws<InvalidOperationException>()
            .WithMessage(NoTransaction);

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(0);

        scenario.Database.ReturnsRow([("count", 5L)]);

        await Assert.That(await Count(locked, api)).IsEqualTo(5L);

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo("SELECT COUNT(*) FROM \"orders\"");
    }

    /// <summary>The async executions throw the refusal from the call, as their other usage errors.</summary>
    [Test]
    public async Task TheAsyncExecutionsThrowTheRefusalBeforeReturningATask()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var locked = session.Query<Order>().SetLockMode(LockMode.Upgrade);

        await Assert
            .That(ThrownByTheCall(() => locked.ListAsync().AsTask())?.Message)
            .IsEqualTo(NoTransaction);

        await Assert
            .That(ThrownByTheCall(() => locked.UniqueResultAsync().AsTask())?.Message)
            .IsEqualTo(NoTransaction);

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedSessionRunsALockedCriteria(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsNoRow();
        await List(session.Query<Order>().SetLockMode(LockMode.UpgradeNoKey), api);

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo(SelectOrders + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task AnUndefinedModeIsRefusedAtTheCall()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var plain = session.Query<Order>();
        var locked = plain.SetLockMode(LockMode.Upgrade);

        await Assert
            .That(() => plain.SetLockMode((LockMode)5))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("lockMode");

        await Assert
            .That(() => locked.SetLockMode((LockMode)(-1)))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("lockMode");
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task UniqueResultLocks(SessionApi api, LockMode lockMode)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await Unique(session.Query<Order>().SetLockMode(lockMode), api);

        await Assert.That(order!.Id).IsEqualTo(OrderId.From(Id));

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo(SelectOrders + ClauseOf(lockMode));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUntrackedRowIsTrackedAndATrackedRowOfTheSameVersionGivesTheTrackedInstance(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "tracked", null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRows(
            OrderRows.Columns(Id, "draft", "not hydrated again", null),
            [Values(OrderRows.Columns(SecondId, "draft", "new", null))]
        );

        var orders = await List(session.Query<Order>().SetLockMode(LockMode.Upgrade), api);

        await Assert.That(orders).Count().IsEqualTo(2);
        await Assert.That(orders[0]).IsSameReferenceAs(tracked);
        await Assert.That(orders[0].Notes).IsEqualTo("tracked");

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(SecondId)))
            .IsSameReferenceAs(orders[1]);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    /// <summary>
    /// The mismatch is recorded while the rows are read and thrown once the reader closed: the row
    /// after the stale one was read and tracked, and the entity keeps the state it had.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedRowWithAnotherVersionIsStaleOnceEveryRowWasRead(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "tracked", null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRows(
            WithVersion(OrderRows.Columns(Id, "draft", "changed elsewhere", null), 4),
            [Values(OrderRows.Columns(SecondId, "draft", "new", null))]
        );

        var disposed = scenario.Database.StatementsDisposed;

        var stale = await Assert
            .That(async () => await List(session.Query<Order>().SetLockMode(LockMode.Upgrade), api))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));
        await Assert.That(tracked!.Notes).IsEqualTo("tracked");
        await Assert.That(tracked.Version).IsEqualTo(3);
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(disposed + 1);

        var second = await session.Get<Order, OrderId>(api, OrderId.From(SecondId));

        await Assert.That(second!.Notes).IsEqualTo("new");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleRowOfUniqueResultIsStaleAndMakesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));
        scenario.Database.ReturnsRow(WithVersion(OrderRows.Columns(Id, "draft", null, null), 2));

        await Assert
            .That(async () =>
                await Unique(session.Query<Order>().SetLockMode(LockMode.Upgrade), api)
            )
            .Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    /// <summary>
    /// Verifies that a stale first row of <c>UniqueResult</c> is reported as stale, and the
    /// transaction made rollback-only, even when a second row of another entity follows it.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleFirstRowWinsOverTheNonUniqueResultThatFollowsIt(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRows(
            WithVersion(OrderRows.Columns(Id, "draft", null, null), 4),
            [Values(OrderRows.Columns(SecondId, "draft", "new", null))]
        );

        await Assert
            .That(async () =>
                await Unique(session.Query<Order>().SetLockMode(LockMode.Upgrade), api)
            )
            .Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleRowDiscardsASuppliedSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));
        scenario.Database.ReturnsRow(WithVersion(OrderRows.Columns(Id, "draft", null, null), 4));

        await Assert
            .That(async () => await List(session.Query<Order>().SetLockMode(LockMode.Upgrade), api))
            .Throws<StaleObjectStateException>();

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(SecondId)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    /// <summary>The check belongs to the locked criteria: the plain one returns the tracked instance, whatever the row holds.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnlockedCriteriaComparesNoVersion(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "tracked", null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRow(
            WithVersion(OrderRows.Columns(Id, "draft", "changed", null), 4)
        );

        var orders = await List(session.Query<Order>(), api);

        await Assert.That(orders.Single()).IsSameReferenceAs(tracked);
        await Assert.That(tracked!.Version).IsEqualTo(3);
    }

    /// <summary>An entity marked for deletion is returned as the plain criteria returns it, with no comparison.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowOfAnEntityMarkedForDeletionIsReturnedAsAPlainCriteriaReturnsIt(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        session.FlushMode = FlushMode.Manual;
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var removed = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        session.Delete(removed!);
        scenario.Database.ReturnsRow(WithVersion(OrderRows.Columns(Id, "draft", null, null), 4));

        var orders = await List(session.Query<Order>().SetLockMode(LockMode.Upgrade), api);

        await Assert.That(orders.Single()).IsSameReferenceAs(removed);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGeneratedVersionAboveInt32IsComparedByAllItsBits(SessionApi api)
    {
        var scenario = BoardScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(BoardVersion));

        var board = await session.Get<Board, Guid>(api, Id);

        scenario.Database.ReturnsRow(BoardRow(BoardVersion));

        var same = await List(session.Query<Board>().SetLockMode(LockMode.UpgradeNoKey), api);

        await Assert.That(same.Single()).IsSameReferenceAs(board);

        // The same low 31 bits as the tracked version: a comparison that dropped the high bit would agree.
        scenario.Database.ReturnsRow(BoardRow(BoardVersion - 0x8000_0000));

        await Assert
            .That(async () =>
                await List(session.Query<Board>().SetLockMode(LockMode.UpgradeNoKey), api)
            )
            .Throws<StaleObjectStateException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CountWithALockSendsNoClause(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("count", 5L)]);

        var count = await Count(Paged(session).SetLockMode(LockMode.Upgrade), api);

        await Assert.That(count).IsEqualTo(5L);

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .IsEqualTo("SELECT COUNT(*) FROM \"orders\"");
    }

    /// <summary>The lock applies to the root rows: the fetch statement is the one an unlocked criteria sends.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFetchWithALockLocksTheParentsStatementOnly(SessionApi api)
    {
        var scenario = BoardScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var fetching = session.Query<Board>().Fetch(BoardAssociations.Cards);

        scenario.Database.ReturnsRow(BoardRow(BoardVersion));
        scenario.Database.ReturnsRow(CardRow());

        var boards = await List(fetching.SetLockMode(LockMode.Upgrade), api);

        await Assert.That(boards.Single().Cards.Single().Title).IsEqualTo("Card");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(SelectBoards + " FOR UPDATE");

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(
                "SELECT \"id\", \"title\", \"xmin\", \"board_id\" FROM \"cards\" WHERE \"board_id\" = $1"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleParentIsThrownBeforeAnyFetchStatement(SessionApi api)
    {
        var scenario = BoardScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(BoardVersion));
        await session.Get<Board, Guid>(api, Id);
        scenario.Database.ReturnsRow(BoardRow(BoardVersion + 1));

        var locked = session
            .Query<Board>()
            .Fetch(BoardAssociations.Cards)
            .SetLockMode(LockMode.Upgrade);

        await Assert.That(async () => await List(locked, api)).Throws<StaleObjectStateException>();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SelectBoards + " FOR UPDATE");
    }

    /// <summary>A locked criteria flushes as any criteria does (a locked <c>Get</c> never does).</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AutoFlushWritesPendingChangesBeforeALockedCriteria(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.ReturnsNoRow();
        await List(session.Query<Order>().SetLockMode(LockMode.Upgrade), api);

        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("UPDATE \"orders\"");

        await Assert
            .That(scenario.Database.Commands[2].Sql)
            .IsEqualTo(SelectOrders + " FOR UPDATE");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockWaitFailureSurfacesUnchangedAndMakesTheTransactionRollbackOnly(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var failure = new FakeDbException("could not obtain lock on row", "55P03");

        scenario.Database.FailsCommand(failure: failure);

        var thrown = await Assert
            .That(async () =>
                await List(session.Query<Order>().SetLockMode(LockMode.UpgradeNoWait), api)
            )
            .Throws<FakeDbException>();

        await Assert.That(thrown).IsSameReferenceAs(failure);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    /// <summary>The tenant predicate stays in the select; the clause follows it and binds nothing more.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedCriteriaWritesTheClauseAfterTheTenantPredicate(SessionApi api)
    {
        var tenant = Guid.Parse("c0000000-0000-0000-0000-000000000001");
        var scenario = LedgerScenario.OpenTenant();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(tenant));
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsNoRow();
        await List(session.Query<TenantLedger>().Take(3).SetLockMode(LockMode.UpgradeNoKey), api);

        var select = scenario.Database.Commands.Single();

        await Assert
            .That(select.Sql)
            .IsEqualTo(
                "SELECT \"id\", \"tenant_id\" FROM \"tenant_ledgers\" WHERE \"tenant_id\" = $1 LIMIT $2 FOR NO KEY UPDATE"
            );

        await Assert.That(select.ParameterText).IsEqualTo($"Guid:{tenant} | Int32:3");
    }

    [Test]
    public async Task ACancelledTokenSendsNothing()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();
        using var cancelled = new CancellationTokenSource();
        var locked = session.Query<Order>().SetLockMode(LockMode.Upgrade);

        await cancelled.CancelAsync();

        await Assert
            .That(async () => await locked.ListAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await locked.UniqueResultAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADisposedSessionRefusesALockedCriteria(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);
        var locked = session.Query<Order>().SetLockMode(LockMode.Upgrade);

        await transaction.Commit(api);
        await session.DisposeAsync();

        await Assert.That(async () => await List(locked, api)).Throws<ObjectDisposedException>();
        await Assert.That(async () => await Unique(locked, api)).Throws<ObjectDisposedException>();
    }

    private static ICriteria<Order> Paged(ISession session) =>
        session.Query<Order>().OrderBy(OrderColumns.Id).Skip(1).Take(2);

    private static async ValueTask<IList<TEntity>> List<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static async ValueTask<TEntity?> Unique<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

    private static async ValueTask<long> Count<TEntity>(ICriteria<TEntity> criteria, SessionApi api)
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.Count() : await criteria.CountAsync();

    private static SessionScenario BoardScenario() =>
        new(catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private static (string Name, object? Value)[] BoardRow(uint version) =>
        [("id", Id), ("title", "Roadmap"), ("xmin", version)];

    private static (string Name, object? Value)[] CardRow() =>
        [("id", CardId), ("title", "Card"), ("xmin", 7u), ("board_id", Id)];

    private static (string Name, object? Value)[] WithVersion(
        (string Name, object? Value)[] order,
        int version
    ) => [.. order.Select(column => column.Name == "version" ? ("version", version) : column)];

    private static object?[] Values((string Name, object? Value)[] row) =>
        [.. row.Select(column => column.Value)];

    private static Exception? ThrownByTheCall(Func<Task> start)
    {
        try
        {
            _ = start();

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
