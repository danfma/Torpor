using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.Albums;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Samples.Tests.Vaults;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>Get</c> with a lock mode over the fake database (ADR-0020, Decision 3): the statement each
/// state of the identity map sends, its parameters and its outcome. An order has a counter version
/// (its rows load with version 3), a board has <c>xmin</c>, a page has none.
/// </summary>
public sealed class LockedGetTests
{
    private const uint BoardVersion = 4_000_000_000;

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid Tenant = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUntrackedIdentifierIsReadWithTheLockAndTracked(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);
        var select = scenario.Database.Commands.Single();

        await Assert.That(select.Sql).IsEqualTo(SelectOrder + " FOR UPDATE");
        await Assert.That(select.ParameterText).IsEqualTo($"Guid:{Id}");
        await Assert.That(order!.Notes).IsEqualTo("fragile");

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(order);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUntrackedIdentifierWithNoRowGivesNullAfterTheStatement(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsNoRow();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);

        await Assert.That(order).IsNull();
        await Assert.That(scenario.Database.Commands.Single().Sql).EndsWith(" FOR UPDATE");
    }

    /// <summary>Requirement 5: a tracked entity goes to the database, locked by its key and its version.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedVersionedEntityIsLockedByItsKeyAndVersionAndReturnedAsItIs(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRow([("id", Id)]);

        var locked = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);
        var verify = scenario.Database.Commands[1];

        await Assert.That(locked).IsSameReferenceAs(tracked);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(verify.Sql).IsEqualTo(VerifyOrder + " FOR UPDATE");
        await Assert.That(verify.ParameterText).IsEqualTo($"Guid:{Id} | Int32:3");
        await Assert.That(locked!.Notes).IsEqualTo("fragile");
        await Assert.That(locked.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedVersionedEntityWhoseRowDoesNotAnswerIsStaleAndKeepsItsState(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var tracked = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsNoRow();

        var stale = await Assert
            .That(async () =>
                await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade)
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));
        await Assert.That(tracked!.Notes).IsEqualTo("fragile");
        await Assert.That(tracked.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedUnversionedEntityIsLockedByItsKeyAloneAndNotRefreshed(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var tracked = await session.Get<Page, string>(api, "about");

        scenario.Database.ReturnsRow([("slug", "about")]);

        var locked = await session.Get<Page, string>(api, "about", LockMode.Upgrade);
        var verify = scenario.Database.Commands[1];

        await Assert.That(locked).IsSameReferenceAs(tracked);
        await Assert.That(verify.Sql).IsEqualTo(VerifyPage + " FOR UPDATE");
        await Assert.That(verify.ParameterText).IsEqualTo("String:about");
        await Assert.That(locked!.Title).IsEqualTo("About");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedUnversionedEntityWhoseRowDoesNotAnswerIsStale(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);
        await session.Get<Page, string>(api, "about");
        scenario.Database.ReturnsNoRow();

        var stale = await Assert
            .That(async () => await session.Get<Page, string>(api, "about", LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Page));
        await Assert.That(stale.Identifier).IsEqualTo("about");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityAddedAndNotFlushedIsReturnedWithoutAStatement(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var added = SessionScenario.NewOrder(Id);

        session.Add(added);

        var locked = await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);

        await Assert.That(locked).IsSameReferenceAs(added);
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityMarkedForDeletionGivesNullWithoutAStatement(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = await session.Get<Page, string>(api, "about");

        session.Delete(page!);

        var locked = await session.Get<Page, string>(api, "about", LockMode.Upgrade);

        await Assert.That(locked).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APendingChangeIsNotFlushedBeforeTheLockAndIsWrittenByTheNextFlush(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("changed");
        scenario.Database.ReturnsRow([("id", Id)]);
        await session.Get<Order, OrderId>(api, OrderId.From(Id), LockMode.Upgrade);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(VerifyOrder + " FOR UPDATE");

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:3");

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);

        await Assert
            .That(scenario.Database.Commands[2].Sql)
            .StartsWith("UPDATE \"orders\" SET \"notes\"");
    }

    /// <summary>The identifier asked finds the entry; the statement binds the key the entry is tracked under.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityWhoseIdentifierWasAlteredInMemoryIsLockedByItsTrackedKey(
        SessionApi api
    )
    {
        var scenario = AlbumScenario.Open();
        var trackedKey = AlbumScenario.Id(1);
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(AlbumScenario.AlbumRow(trackedKey, "Kind"));

        var album = await session.Get<Album, Guid>(api, trackedKey);

        album!.ChangeIdTo(AlbumScenario.Id(2));
        scenario.Database.ReturnsRow([("id", trackedKey)]);

        var locked = await session.Get<Album, Guid>(api, trackedKey, LockMode.Upgrade);
        var verify = scenario.Database.Commands[1];

        await Assert.That(locked).IsSameReferenceAs(album);

        await Assert
            .That(verify.Sql)
            .IsEqualTo("SELECT \"id\" FROM \"albums\" WHERE \"id\" = $1 FOR UPDATE");

        await Assert.That(verify.ParameterText).IsEqualTo($"Guid:{trackedKey}");
    }

    /// <summary>ADR-0016: Npgsql cannot bind a bare <c>uint</c>, and PostgreSQL compares <c>xid = int4</c>.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGeneratedVersionIsBoundAsInt4WhenATrackedEntityIsLocked(SessionApi api)
    {
        var scenario = BoardScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("title", "Roadmap"), ("xmin", BoardVersion)]);

        var board = await session.Get<Board, Guid>(api, Id);

        scenario.Database.ReturnsRow([("id", Id)]);

        var locked = await session.Get<Board, Guid>(api, Id, LockMode.Upgrade);
        var verify = scenario.Database.Commands[1];

        await Assert.That(locked).IsSameReferenceAs(board);

        await Assert
            .That(verify.Sql)
            .IsEqualTo(
                "SELECT \"id\" FROM \"boards\" WHERE \"id\" = $1 AND \"xmin\" = $2 FOR UPDATE"
            );

        await Assert
            .That(verify.ParameterText)
            .IsEqualTo($"Guid:{Id} | Int32:{unchecked((int)BoardVersion)}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedEntityIsReadAndLockedWithTheTenantPredicate(SessionApi api)
    {
        var scenario = LedgerScenario.OpenTenant();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("tenant_id", Tenant)]);

        var ledger = await session.Get<TenantLedger, Guid>(api, Id, LockMode.Upgrade);
        var select = scenario.Database.Commands.Single();

        await Assert.That(ledger).IsNotNull();

        await Assert
            .That(select.Sql)
            .IsEqualTo(
                "SELECT \"id\", \"tenant_id\" FROM \"tenant_ledgers\" WHERE \"id\" = $1 AND \"tenant_id\" = $2 FOR UPDATE"
            );

        await Assert.That(select.ParameterText).IsEqualTo($"Guid:{Id} | Guid:{Tenant}");
    }

    /// <summary>A row of another tenant is not visible: for a tracked entity that is a stale lock, not a null.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedTrackedEntityWhoseRowBecameInvisibleIsStale(SessionApi api)
    {
        var scenario = LedgerScenario.OpenTenant();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("tenant_id", Tenant)]);
        await session.Get<TenantLedger, Guid>(api, Id);
        scenario.Database.ReturnsNoRow();

        await Assert
            .That(async () => await session.Get<TenantLedger, Guid>(api, Id, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        var verify = scenario.Database.Commands[1];

        await Assert
            .That(verify.Sql)
            .IsEqualTo(
                "SELECT \"id\" FROM \"tenant_ledgers\" WHERE \"id\" = $1 AND \"tenant_id\" = $2 FOR UPDATE"
            );

        await Assert.That(verify.ParameterText).IsEqualTo($"Guid:{Id} | Guid:{Tenant}");
    }

    /// <summary>
    /// Under a case-insensitive key the row read for <c>"ABC"</c> is the one tracked as <c>"abc"</c>:
    /// it is locked already, so its version is compared with the tracked one in memory.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissThatResolvesToATrackedEntityWithAnotherVersionIsStale(SessionApi api)
    {
        var scenario = VaultScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(VaultRow("abc", "Old", version: 3));

        var tracked = await session.Get<Vault, string>(api, "abc");

        scenario.Database.ReturnsRow(VaultRow("abc", "Changed elsewhere", version: 4));

        var stale = await Assert
            .That(async () => await session.Get<Vault, string>(api, "ABC", LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Vault));
        await Assert.That(stale.Identifier).IsEqualTo("abc");
        await Assert.That(tracked!.Label).IsEqualTo("Old");
        await Assert.That(tracked.Version).IsEqualTo(3);
        await Assert.That(scenario.Database.Commands[1].ParameterText).IsEqualTo("String:ABC");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissThatResolvesToATrackedEntityWithTheSameVersionReturnsIt(SessionApi api)
    {
        var scenario = VaultScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(VaultRow("abc", "Old", version: 3));

        var tracked = await session.Get<Vault, string>(api, "abc");

        scenario.Database.ReturnsRow(VaultRow("abc", "Not hydrated again", version: 3));

        var locked = await session.Get<Vault, string>(api, "ABC", LockMode.Upgrade);

        await Assert.That(locked).IsSameReferenceAs(tracked);
        await Assert.That(locked!.Label).IsEqualTo("Old");
    }

    /// <summary>A row that resolves to an entity marked for deletion gives null, as the plain <c>Get</c> does.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissThatResolvesToAnEntityMarkedForDeletionGivesNull(SessionApi api)
    {
        var scenario = VaultScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(VaultRow("abc", "Old", version: 3));

        var tracked = await session.Get<Vault, string>(api, "abc");

        session.Delete(tracked!);
        scenario.Database.ReturnsRow(VaultRow("abc", "Changed elsewhere", version: 4));

        var locked = await session.Get<Vault, string>(api, "ABC", LockMode.Upgrade);

        await Assert.That(locked).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task EachModeWritesItsClauseInTheReadAndInTheVerification(
        SessionApi api,
        LockMode lockMode
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id), lockMode);
        scenario.Database.ReturnsRow([("id", Id)]);
        await session.Get<Order, OrderId>(api, OrderId.From(Id), lockMode);

        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(SelectOrder + ClauseOf(lockMode));

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(VerifyOrder + ClauseOf(lockMode));
    }

    /// <summary>One factory sends each mode's clause in both statements: the text of one lock is never sent for another.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OneFactorySendsADifferentClauseForEachModeInBothStatements(SessionApi api)
    {
        var scenario = new SessionScenario();

        var modes = new[] { LockMode.Upgrade, LockMode.UpgradeNoKey, LockMode.UpgradeNoWait };

        foreach (var lockMode in modes)
        {
            await using var session = scenario.Factory.OpenSession();
            await using var transaction = await session.Begin(api);

            scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
            await session.Get<Order, OrderId>(api, OrderId.From(Id), lockMode);
            scenario.Database.ReturnsRow([("id", Id)]);
            await session.Get<Order, OrderId>(api, OrderId.From(Id), lockMode);
        }

        var sent = scenario.Database.Commands.Select(command => command.Sql);

        var expected = new[]
        {
            SelectOrder + " FOR UPDATE",
            VerifyOrder + " FOR UPDATE",
            SelectOrder + " FOR NO KEY UPDATE",
            VerifyOrder + " FOR NO KEY UPDATE",
            SelectOrder + " FOR UPDATE NOWAIT",
            VerifyOrder + " FOR UPDATE NOWAIT",
        };

        await Assert.That(string.Join("\n", sent)).IsEqualTo(string.Join("\n", expected));
    }

    private static SessionScenario PageScenario() =>
        new(catalog => catalog.Add<PagePersistence, Page, string, PageSnapshot>());

    private static SessionScenario VaultScenario() =>
        new(catalog => catalog.Add<VaultPersistence, Vault, string, VaultSnapshot>());

    private static SessionScenario BoardScenario() =>
        new(catalog =>
        {
            catalog.Add<BoardPersistence, Board, Guid, BoardSnapshot>();
            catalog.Add<CardPersistence, Card, Guid, CardSnapshot>();
        });

    private static (string Name, object? Value)[] VaultRow(
        string code,
        string label,
        int version
    ) => [("code", code), ("label", label), ("version", version)];
}
