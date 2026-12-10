using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Albums;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Pages;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Sessions.LockStatements;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>Lock</c> over the fake database (ADR-0020, Decision 4): the statement and the outcomes of a
/// tracked entity's locked <c>Get</c>, and what it refuses. An order has a counter version (its
/// rows load with version 3); a page has none.
/// </summary>
public sealed class SessionLockTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedVersionedEntityIsLockedByItsKeyAndVersion(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRow([("id", Id)]);
        await session.Lock(api, order!, LockMode.Upgrade);

        var verify = scenario.Database.Commands[1];

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(verify.Sql).IsEqualTo(VerifyOrder + " FOR UPDATE");
        await Assert.That(verify.ParameterText).IsEqualTo($"Guid:{Id} | Int32:3");
        await Assert.That(order!.Notes).IsEqualTo("fragile");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedUnversionedEntityIsLockedByItsKeyAlone(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = await session.Get<Page, string>(api, "about");

        scenario.Database.ReturnsRow([("slug", "about")]);
        await session.Lock(api, page!, LockMode.Upgrade);

        var verify = scenario.Database.Commands[1];

        await Assert.That(verify.Sql).IsEqualTo(VerifyPage + " FOR UPDATE");
        await Assert.That(verify.ParameterText).IsEqualTo("String:about");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionedEntityWhoseRowDoesNotAnswerIsStaleAndKeepsItsState(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsNoRow();

        var stale = await Assert
            .That(async () => await session.Lock(api, order!, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Order));
        await Assert.That(stale.Identifier).IsEqualTo(OrderId.From(Id));
        await Assert.That(order!.Notes).IsEqualTo("fragile");
        await Assert.That(order.Version).IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnversionedEntityWhoseRowDoesNotAnswerIsStale(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = await session.Get<Page, string>(api, "about");

        scenario.Database.ReturnsNoRow();

        var stale = await Assert
            .That(async () => await session.Lock(api, page!, LockMode.Upgrade))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo("about");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityAddedAndNotFlushedSendsNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);
        var added = SessionScenario.NewOrder(Id);

        session.Add(added);
        await session.Lock(api, added, LockMode.Upgrade);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    /// <summary>NHibernate's <c>Lock</c> reassociates a detached instance; Torpor's does not (deviation D4).</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInstanceTheSessionDoesNotTrackIsRefusedWithoutAStatement(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotTracked);

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnotherInstanceWithATrackedIdentifierIsRefused(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));
        await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert
            .That(async () =>
                await session.Lock(api, SessionScenario.NewOrder(Id), LockMode.Upgrade)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotTracked);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEntityMarkedForDeletionIsRefusedWithoutAStatement(SessionApi api)
    {
        var scenario = PageScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("slug", "about"), ("title", "About")]);

        var page = await session.Get<Page, string>(api, "about");

        session.Delete(page!);

        await Assert
            .That(async () => await session.Lock(api, page!, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(NotTracked);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    /// <summary>The instance is found by reference when its identifier no longer finds it; the statement binds the tracked key.</summary>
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
        await session.Lock(api, album, LockMode.Upgrade);

        var verify = scenario.Database.Commands[1];

        await Assert
            .That(verify.Sql)
            .IsEqualTo("SELECT \"id\" FROM \"albums\" WHERE \"id\" = $1 FOR UPDATE");

        await Assert.That(verify.ParameterText).IsEqualTo($"Guid:{trackedKey}");
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task EachModeWritesItsClauseInTheVerification(SessionApi api, LockMode lockMode)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.ReturnsRow([("id", Id)]);
        await session.Lock(api, order!, lockMode);

        await Assert
            .That(scenario.Database.Commands[^1].Sql)
            .IsEqualTo(VerifyOrder + ClauseOf(lockMode));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullEntityIsRefusedWhateverTheMode(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Lock<Order>(api, null!, LockMode.Upgrade))
            .Throws<ArgumentNullException>();

        await Assert
            .That(async () => await session.Lock<Order>(api, null!, LockMode.None))
            .Throws<ArgumentNullException>();
    }

    private static SessionScenario PageScenario() =>
        new(catalog => catalog.Add<PagePersistence, Page, string, PageSnapshot>());
}
