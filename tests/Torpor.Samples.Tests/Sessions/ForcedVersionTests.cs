using System;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Binders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>LockMode.Force</c> over the fake database (ADR-0020, Amendment 4): the version-only statement
/// of a counter and of an <c>xmin</c> entity, how the version moves, and a stale row. An order has a
/// counter version (its rows load with version 3), a board has <c>xmin</c>, a cabinet has a counter
/// and a tenant.
/// </summary>
public sealed class ForcedVersionTests
{
    private const uint Loaded = 4_000_000_000;

    private const string ForceOrder =
        "UPDATE \"orders\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3";

    private const string ForceBoard =
        "UPDATE \"boards\" SET \"id\" = \"id\" WHERE \"id\" = $1 AND \"xmin\" = $2 RETURNING \"xmin\"";

    private const string ForceCabinet =
        "UPDATE \"cabinets\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3 AND \"tenant_id\" = $4";

    private const string UpdateOrder =
        "UPDATE \"orders\" SET \"notes\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    private const string UpdateBoard =
        "UPDATE \"boards\" SET \"title\" = $1 WHERE \"id\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\"";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockOfACounterEntitySendsTheVersionOnlyUpdateAndAdvancesTheVersion(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await session.Lock(api, order!, LockMode.Force);

        var force = scenario.Database.Commands[1];

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(force.Sql).IsEqualTo(ForceOrder);
        await Assert.That(force.ParameterText).IsEqualTo($"Int32:4 | Guid:{Id} | Int32:3");
        await Assert.That(force.InTransaction).IsTrue();
        await Assert.That(order!.Version).IsEqualTo(4);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetOfATrackedCounterEntitySendsTheSameStatementAndReturnsTheInstance(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var forced = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force);

        await Assert.That(forced).IsSameReferenceAs(order);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(ForceOrder);

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Int32:4 | Guid:{Id} | Int32:3");

        await Assert.That(order!.Version).IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockOfAnXminEntitySendsTheKeyToItselfAndTakesTheReturnedVersion(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        var board = await session.Get<Board, Guid>(api, Id);

        scenario.Database.ReturnsVersions(Loaded + 1);
        await session.Lock(api, board!, LockMode.Force);

        var force = scenario.Database.Commands[1];

        await Assert.That(force.Sql).IsEqualTo(ForceBoard);

        // The xid above int.MaxValue travels as the int4 that holds its bits, as every xmin predicate does.
        await Assert
            .That(force.ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:{unchecked((int)Loaded)}");

        await Assert.That(board!.RowVersion).IsEqualTo(Loaded + 1);
        await Assert.That(scenario.Database.WriteReaders).IsEqualTo(1);
        await Assert.That(scenario.Database.WriteNonQueries).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetOfATrackedXminEntitySendsTheSameStatementAndReturnsTheInstance(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        var board = await session.Get<Board, Guid>(api, Id);

        scenario.Database.ReturnsVersions(Loaded + 1);

        var forced = await session.Get<Board, Guid>(api, Id, LockMode.Force);

        await Assert.That(forced).IsSameReferenceAs(board);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(ForceBoard);
        await Assert.That(board!.RowVersion).IsEqualTo(Loaded + 1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantEntityCarriesItsTenantInTheStatement(SessionApi api)
    {
        var scenario = TenantScenario();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("tenant_id", Tenant), ("version", 2)]);

        var cabinet = await session.Get<Cabinet, Guid>(api, Id);

        await session.Lock(api, cabinet!, LockMode.Force);

        var force = scenario.Database.Commands[1];

        await Assert.That(force.Sql).IsEqualTo(ForceCabinet);

        await Assert
            .That(force.ParameterText)
            .IsEqualTo($"Int32:3 | Guid:{Id} | Int32:2 | Guid:{Tenant}");

        await Assert.That(cabinet!.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleCounterRowThrowsLeavesTheVersionAndFailsTheTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.AffectsRows(0);

        var stale = await Assert
            .That(async () => await session.Lock(api, order!, LockMode.Force))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));
        await Assert.That(order!.Version).IsEqualTo(3);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleXminRowThrowsLeavesTheVersionAndFailsTheTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        var board = await session.Get<Board, Guid>(api, Id);

        scenario.Database.ReturnsVersions((uint?)null);

        var stale = await Assert
            .That(async () => await session.Get<Board, Guid>(api, Id, LockMode.Force))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Board));
        await Assert.That(stale.Identifier).IsEqualTo(Id);
        await Assert.That(board!.RowVersion).IsEqualTo(Loaded);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    /// <summary>The column change was pending when the version moved: the flush checks the version the row now holds and increments again, as in NHibernate.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACounterColumnChangeFlushedAfterTheForceIsAnOrdinaryCheckedUpdate(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        order.Annotate("handle with care");
        await session.Lock(api, order, LockMode.Force);
        await session.Flush(api);

        var update = scenario.Database.Commands[^1];

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(update.Sql).IsEqualTo(UpdateOrder);

        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:handle with care | Int32:5 | Guid:{Id} | Int32:4");

        await Assert.That(order.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnXminColumnChangeFlushedAfterTheForceChecksTheVersionTheForceReturned(
        SessionApi api
    )
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(BoardRow(Loaded));

        var board = (await session.Get<Board, Guid>(api, Id))!;

        board.Rename("Plan");
        // Both writes are of one transaction: PostgreSQL returns the same xmin for each.
        scenario.Database.ReturnsVersions(Loaded + 1, Loaded + 1);
        await session.Lock(api, board, LockMode.Force);
        await session.Flush(api);

        var update = scenario.Database.Commands[^1];

        await Assert.That(update.Sql).IsEqualTo(UpdateBoard);

        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:Plan | Guid:{Id} | Int32:{unchecked((int)(Loaded + 1))}");

        await Assert.That(board.RowVersion).IsEqualTo(Loaded + 1);
    }

    /// <summary>Nothing is remembered between calls (no transaction-scoped state): each Force increments.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoForcesIncrementTwiceEachAgainstTheVersionTheFirstWrote(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        await session.Lock(api, order, LockMode.Force);
        await session.Lock(api, order, LockMode.Force);

        await Assert
            .That(scenario.Database.Commands[2].ParameterText)
            .IsEqualTo($"Int32:5 | Guid:{Id} | Int32:4");

        await Assert.That(order.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedStatementLeavesTheVersionAndFailsTheTransaction(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        scenario.Database.FailsCommand();

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Force))
            .Throws<InvalidOperationException>();

        await Assert.That(order.Version).IsEqualTo(3);

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedSessionForcesInsideTheApplicationsTransaction(SessionApi api)
    {
        var scenario = Scenario();
        var (session, _) = OpenSupplied(scenario);

        await using var disposable = session;

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await session.Lock(api, order!, LockMode.Force);

        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(ForceOrder);
        await Assert.That(order!.Version).IsEqualTo(4);
    }

    /// <summary>A new entity has no row yet: its INSERT will hold the lock, as for every other mode.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewEntityIsNotForcedAndKeepsItsVersion(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var added = SessionScenario.NewOrder(Id);

        session.Add(added);
        await session.Lock(api, added, LockMode.Force);

        var found = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force);

        await Assert.That(found).IsSameReferenceAs(added);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityMarkedForDeletionIsAMissForAGetAndRefusedByALock(SessionApi api)
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));
        scenario.Database.ReturnsNoOrderLines();

        var order = (await session.Get<Order, OrderId>(api, OrderId.From(Id)))!;

        session.Delete(order);

        var found = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Force);

        await Assert.That(found).IsNull();

        await Assert
            .That(async () => await session.Lock(api, order, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotTracked);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AlreadyCancelledTokenSendsNothing()
    {
        var scenario = Scenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = (await session.GetAsync<Order, OrderId>(OrderId.From(Id)))!;
        using var source = new CancellationTokenSource();

        await source.CancelAsync();

        await Assert
            .That(async () => await session.LockAsync(order, LockMode.Force, source.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () =>
                await session.GetAsync<Order, OrderId>(
                    OrderId.From(Id),
                    LockMode.Force,
                    source.Token
                )
            )
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(order.Version).IsEqualTo(3);
    }

    private static SessionScenario Scenario() => new(register: Register);

    /// <summary>A catalog with a tenant-scoped type requires a tenant of every session, so the cabinet has its own.</summary>
    private static SessionScenario TenantScenario() =>
        new(register: catalog =>
        {
            catalog.Add<CabinetPersistence, Cabinet, Guid, CabinetSnapshot>();
            catalog.Add<DrawerPersistence, Drawer, Guid, DrawerSnapshot>();
        });

    private static void Register(MappingCatalog catalog)
    {
        SessionScenario.RegisterOrdersAndLabels(catalog);
        catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
        catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        catalog.Add<PagePersistence, Page, string, PageSnapshot>();
    }

    private static (string Name, object? Value)[] BoardRow(uint version) =>
        [("id", Id), ("title", "Roadmap"), ("xmin", version)];
}
