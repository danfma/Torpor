using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.ReadOnly;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Direct untracked reads by identifier (<c>Get</c> and <c>Refresh</c>) on a stateless session
/// (ADR-0033, Decisions 1 and 5): every call queries the database and hydrates or overwrites
/// without an identity map, snapshot, capture or dirty check, and respects supported lock modes.
/// </summary>
public sealed class StatelessGetAndRefreshTests
{
    private sealed class UnmappedEntity;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAlwaysQueriesTheDatabaseAndReturnsAFreshInstanceWithoutTracking(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "first", 3, 7));
        world.ReturnsCrates((1, "first", 3, 7));

        await using var session = world.Open();
        var log = PersistenceLog.Start();

        var first = await session.Get<Crate, int>(api, 1);
        var second = await session.Get<Crate, int>(api, 1);

        await Assert.That(first).IsNotNull();
        await Assert.That(second).IsNotNull();
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That(first!.Title).IsEqualTo("first");
        await Assert.That(first.Version).IsEqualTo(3);
        await Assert.That(first.Depot.HasValue).IsTrue();
        await Assert.That(first.Depot.Key).IsEqualTo(7);
        await Assert.That(world.Texts).Count().IsEqualTo(2);
        await Assert.That(log).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetReturnsNullWhenNoRowExists(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsNoRows("id", "title", "version", "depot_id");

        await using var session = world.Open();

        var crate = await session.Get<Crate, int>(api, 404);

        await Assert.That(crate).IsNull();
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetRefusesWrongIdentifierTypeAndUnmappedEntityBeforeAnySql(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(async () => await session.Get<UnmappedEntity, int>(api, 1))
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () => await session.Get<Crate, long>(api, 1L))
            .Throws<InvalidOperationException>();

        // Populate the crate reader slot first, then probe it with the wrong key type again.
        world.ReturnsNoRows("id", "title", "version", "depot_id");
        _ = await session.Get<Crate, int>(api, 1);

        await Assert
            .That(async () => await session.Get<Crate, long>(api, 1L))
            .Throws<InvalidOperationException>();

        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.None, "")]
    [Arguments(SessionApi.Async, LockMode.None, "")]
    [Arguments(SessionApi.Sync, LockMode.Upgrade, "FOR UPDATE")]
    [Arguments(SessionApi.Async, LockMode.Upgrade, "FOR UPDATE")]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    public async Task GetEmitsExpectedSqlForSupportedLockModes(
        SessionApi api,
        LockMode lockMode,
        string expectedClause
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "locked", 2, null));

        await using var session = world.Open();
        using var transaction = lockMode == LockMode.None ? null : await session.Begin(api);

        var crate = await session.Get<Crate, int>(api, 1, lockMode);

        await Assert.That(crate).IsNotNull();
        await Assert.That(world.Texts).Count().IsEqualTo(1);

        if (expectedClause.Length == 0)
        {
            await Assert.That(world.Texts[0]).DoesNotContain("FOR UPDATE");
        }
        else
        {
            await Assert.That(world.Texts[0]).EndsWith(expectedClause);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetRefusesForceUndefinedAndUnlockedTransactionLocksBeforeSql(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(async () => await session.Get<Crate, int>(api, 1, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LockMode.Force");

        await Assert
            .That(async () => await session.Get<Crate, int>(api, 1, (LockMode)99))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(async () => await session.Get<Crate, int>(api, 1, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshOverwritesMembersResetsLoadedReferencesWhenKeyChangesAndLeavesCollectionsUntouched(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "refreshed", 8, 22));
        world.ReturnsCrates((1, "cleared", 9, null));

        await using var session = world.Open();
        var crate = new Crate(1, "stale") { Version = 2 };
        var existingSlat = new Slat(5, "local");
        var originalList = crate.Slats;

        originalList.Add(existingSlat);
        crate.StoreIn(new Depot(10, "old depot"));

        var log = PersistenceLog.Start();

        await session.Refresh(api, crate);

        await Assert.That(crate.Title).IsEqualTo("refreshed");
        await Assert.That(crate.Version).IsEqualTo(8);
        await Assert.That(crate.Depot.IsLoaded).IsFalse();
        await Assert.That(crate.Depot.HasValue).IsTrue();
        await Assert.That(crate.Depot.Key).IsEqualTo(22);
        await Assert.That(crate.Slats).IsSameReferenceAs(originalList);
        await Assert.That(crate.Slats).Count().IsEqualTo(1);
        await Assert.That(crate.Slats[0]).IsSameReferenceAs(existingSlat);
        await Assert.That(log.SequenceEqual(["Refresh 1"])).IsTrue();

        await session.Refresh(api, crate);

        await Assert.That(crate.Title).IsEqualTo("cleared");
        await Assert.That(crate.Version).IsEqualTo(9);
        await Assert.That(crate.Depot.IsLoaded).IsFalse();
        await Assert.That(crate.Depot.HasValue).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.None, "")]
    [Arguments(SessionApi.Async, LockMode.None, "")]
    [Arguments(SessionApi.Sync, LockMode.Upgrade, "FOR UPDATE")]
    [Arguments(SessionApi.Async, LockMode.Upgrade, "FOR UPDATE")]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait, "FOR UPDATE NOWAIT")]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey, "FOR NO KEY UPDATE")]
    public async Task RefreshEmitsExpectedSqlForSupportedLockModes(
        SessionApi api,
        LockMode lockMode,
        string expectedClause
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "locked", 4, null));

        await using var session = world.Open();
        using var transaction = lockMode == LockMode.None ? null : await session.Begin(api);
        var crate = new Crate(1, "old");

        await session.Refresh(api, crate, lockMode);

        await Assert.That(crate.Title).IsEqualTo("locked");
        await Assert.That(crate.Version).IsEqualTo(4);

        if (expectedClause.Length == 0)
        {
            await Assert.That(world.Texts[0]).DoesNotContain("FOR UPDATE");
        }
        else
        {
            await Assert.That(world.Texts[0]).EndsWith(expectedClause);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshThrowsObjectNotFoundWithDecision9MessageWhenRowIsMissing(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsNoRows("id", "title", "version", "depot_id");

        await using var session = world.Open();
        var crate = new Crate(1, "kept") { Version = 5 };

        var failure = await Assert
            .That(async () => await session.Refresh(api, crate))
            .Throws<ObjectNotFoundException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Crate));
        await Assert.That(failure.Identifier).IsEqualTo(1);
        await Assert.That(failure.Message).Contains("cannot be refreshed");
        await Assert.That(crate.Title).IsEqualTo("kept");
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshValidatesArgumentsLockModesAndTransactionRulesBeforeSql(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var crate = new Crate(1, "title");

        await Assert
            .That(async () => await session.Refresh<Crate>(api, null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(async () => await session.Refresh(api, new UnmappedEntity()))
            .Throws<InvalidOperationException>();

        await Assert
            .That(async () => await session.Refresh(api, crate, LockMode.Force))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LockMode.Force");

        await Assert
            .That(async () => await session.Refresh(api, crate, (LockMode)99))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(async () => await session.Refresh(api, crate, LockMode.Upgrade))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshLeavesInstanceUntouchedWhenRowConverterFails(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsTallies((5, "after", "BAD", 9, 44));

        await using var session = world.Open();
        var oldDepot = new Depot(10, "OldDepot");
        var tally = new Tally(5, "before", new StrictCode("OK")) { Version = 3 };

        tally.StoreIn(oldDepot);

        await Assert
            .That(async () => await session.Refresh(api, tally))
            .Throws<FormatException>()
            .WithMessageContaining("BAD");

        await Assert.That(tally.Title).IsEqualTo("before");
        await Assert.That(tally.Code).IsEqualTo(new StrictCode("OK"));
        await Assert.That(tally.Version).IsEqualTo(3);
        await Assert.That(tally.Depot.IsLoaded).IsTrue();
        await Assert.That(tally.Depot.Key).IsEqualTo(10);
        await Assert.That(tally.Depot.Target).IsSameReferenceAs(oldDepot);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }
}
