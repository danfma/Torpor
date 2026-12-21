using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// The flag of a query (ADR-0032, Decisions 1, 4 and 5): a criteria's and a native query's
/// <c>SetReadOnly</c> overrides the session's <c>DefaultReadOnly</c> both ways, the rows of a
/// criteria's fetches take the criteria's mode, a writable query promotes the read-only instances
/// its rows and fetches meet, and a read-only one promotes none.
/// </summary>
public sealed class ReadOnlyQueriesTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyCriteriaInAWritableSessionReadsItsRowsAndFetchesReadOnlyAndWritesNoChange(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        var folio = (
            await session
                .Query<Folio>()
                .SetReadOnly(true)
                .Fetch(FolioAssociations.Leaves)
                .Fetch(FolioAssociations.Binder)
                .List(api)
        ).Single();
        var leaf = folio.Leaves.Single();

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(session.IsReadOnly(leaf)).IsTrue();
        await Assert.That(session.IsReadOnly(folio.Binder.Target!)).IsTrue();

        folio.Title = "changed";
        leaf.Text = "changed";

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(log).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWritableCriteriaUnderTheReadOnlyDefaultReadsItsRowsAndFetchesWritable(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = (
            await session
                .Query<Folio>()
                .SetReadOnly(false)
                .Fetch(FolioAssociations.Leaves)
                .Fetch(FolioAssociations.Binder)
                .List(api)
        ).Single();

        await Assert.That(session.IsReadOnly(folio)).IsFalse();
        await Assert.That(session.IsReadOnly(folio.Leaves.Single())).IsFalse();
        await Assert.That(session.IsReadOnly(folio.Binder.Target!)).IsFalse();

        folio.Title = "changed";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyNativeQueryInAWritableSessionReadsItsRowsReadOnlyAndWritesNoChange(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        var listed = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .SetReadOnly(true)
            .AddEntity<Folio>()
            .List(api);

        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();

        listed[0].Title = "changed";
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
        await Assert.That(log).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWritableNativeQueryUnderTheReadOnlyDefaultReadsItsRowsWritable(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .SetReadOnly(false)
            .AddEntity<Folio>()
            .UniqueResult(api);

        await Assert.That(session.IsReadOnly(folio!)).IsFalse();

        folio!.Title = "changed";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios")).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    public async Task ANativeQueryKeepsTheModeItSetWhateverTheDefaultIsWhenItRuns(
        SessionApi api,
        bool readOnly
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();
        var query = session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .SetReadOnly(!readOnly)
            .SetReadOnly(readOnly)
            .AddEntity<Folio>();

        session.DefaultReadOnly = !readOnly;

        var listed = await query.List(api);

        await Assert.That(session.IsReadOnly(listed.Single())).IsEqualTo(readOnly);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWritableCriteriaUnderTheReadOnlyDefaultPromotesItsRootAndFetchedRows(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", version: 3, binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);
        var leaf = await session.Get<Leaf, int>(api, 10);
        var binder = await session.Get<Binder, int>(api, 7);

        var listed = await session
            .Query<Folio>()
            .SetReadOnly(false)
            .Fetch(FolioAssociations.Leaves)
            .Fetch(FolioAssociations.Binder)
            .List(api);

        await Assert.That(listed.Single()).IsSameReferenceAs(folio);
        await Assert.That(folio!.Leaves.Single()).IsSameReferenceAs(leaf);
        await Assert.That(folio.Binder.Target).IsSameReferenceAs(binder);
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
        await Assert.That(session.IsReadOnly(leaf!)).IsFalse();
        await Assert.That(session.IsReadOnly(binder!)).IsFalse();
        await Assert.That(session.IsDirty()).IsFalse();

        folio.Title = "edited";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios").Single()).Contains("\"version\" = $");
        await Assert.That(world.Binder.Calls).Contains("Add<String>(edited)");
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(3)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWritableNativeQueryUnderTheReadOnlyDefaultPromotesTheInstancesItMeets(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);
        var listed = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .SetReadOnly(false)
            .AddEntity<Folio>()
            .List(api);

        await Assert.That(listed[0]).IsSameReferenceAs(folio);
        await Assert.That(listed.Any(session.IsReadOnly)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyCriteriaAndItsFetchesLeaveEveryInstanceTheyMeetInItsMode(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithFolio(2, "two", binder: 8)
            .WithLeaf(10, 1)
            .WithLeaf(20, 2)
            .WithBinder(7, "seven")
            .WithBinder(8, "eight");
        await using var session = world.Factory.OpenSession();
        var writable = await session.Get<Folio, int>(api, 1);
        var writableLeaf = await session.Get<Leaf, int>(api, 10);
        var writableBinder = await session.Get<Binder, int>(api, 7);

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<Folio, int>(api, 2);
        var readOnlyLeaf = await session.Get<Leaf, int>(api, 20);
        var readOnlyBinder = await session.Get<Binder, int>(api, 8);

        session.DefaultReadOnly = false;

        var listed = await session
            .Query<Folio>()
            .SetReadOnly(true)
            .Fetch(FolioAssociations.Leaves)
            .Fetch(FolioAssociations.Binder)
            .List(api);

        await Assert
            .That(listed)
            .IsEquivalentTo(new[] { writable!, readOnly! }, CollectionOrdering.Matching);
        await Assert.That(writable!.Leaves.Single()).IsSameReferenceAs(writableLeaf);
        await Assert.That(readOnly!.Binder.Target).IsSameReferenceAs(readOnlyBinder);
        await Assert.That(session.IsReadOnly(writable)).IsFalse();
        await Assert.That(session.IsReadOnly(writableLeaf!)).IsFalse();
        await Assert.That(session.IsReadOnly(writableBinder!)).IsFalse();
        await Assert.That(session.IsReadOnly(readOnly)).IsTrue();
        await Assert.That(session.IsReadOnly(readOnlyLeaf!)).IsTrue();
        await Assert.That(session.IsReadOnly(readOnlyBinder!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyNativeQueryLeavesEveryInstanceItMeetsInItsMode(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();
        var writable = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<Folio, int>(api, 2);

        session.DefaultReadOnly = false;

        var listed = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .SetReadOnly(true)
            .AddEntity<Folio>()
            .List(api);

        await Assert
            .That(listed)
            .IsEquivalentTo(new[] { writable!, readOnly! }, CollectionOrdering.Matching);
        await Assert.That(session.IsReadOnly(writable!)).IsFalse();
        await Assert.That(session.IsReadOnly(readOnly!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadAfterAReadOnlyCriteriaReadsInTheSessionsDefault(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();
        var folio = (await session.Query<Folio>().SetReadOnly(true).List(api)).Single();

        await session.Initialize(api, folio.Leaves);
        await session.Initialize(api, folio, FolioAssociations.Binder);

        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(session.IsReadOnly(folio.Leaves.Single())).IsFalse();
        await Assert.That(session.IsReadOnly(folio.Binder.Target!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryModifierKeepsTheModeTheLastSetReadOnlyWinsAndTheCriteriaStaysUnchanged(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();
        var readOnly = session.Query<Folio>().SetReadOnly(true);
        var writable = readOnly.SetReadOnly(false);

        var listed = await readOnly
            .Where(FolioColumns.Title.Ne("none"))
            .OrderBy(FolioColumns.Title)
            .OrderBy(FolioColumns.Id.Desc())
            .Skip(0)
            .Take(5)
            .Fetch(FolioAssociations.Leaves)
            .List(api);

        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();

        // The writable criteria made from the read-only one keeps no OrderBy, so compare as a set.
        var promoted = await writable.List(api);

        await Assert.That(promoted).IsEquivalentTo(listed, CollectionOrdering.Any);
        await Assert.That(promoted.Any(session.IsReadOnly)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedReadOnlyCriteriaLocksItsRowsAndTheModeOutlivesTheLock(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        var locked = session.Query<Folio>().SetReadOnly(true).SetLockMode(LockMode.Upgrade);
        var listed = await locked.List(api);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(listed[0]).IsSameReferenceAs(folio);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();

        var unlocked = await session
            .Query<Folio>()
            .SetLockMode(LockMode.Upgrade)
            .SetReadOnly(true)
            .SetLockMode(LockMode.None)
            .List(api);

        await Assert.That(world.Texts[^1]).DoesNotContain("FOR UPDATE");
        await Assert.That(unlocked.All(session.IsReadOnly)).IsTrue();
        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedReadOnlyCriteriasUniqueResultLocksItsRowAndReadsItReadOnly(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        var folio = await session
            .Query<Folio>()
            .Where(FolioColumns.Id.Eq(1))
            .SetReadOnly(true)
            .SetLockMode(LockMode.Upgrade)
            .UniqueResult(api);

        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(folio!.Id).IsEqualTo(1);
        await Assert.That(session.IsReadOnly(folio)).IsTrue();

        folio.Title = "changed";
        await session.Flush(api);

        await Assert.That(world.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACountAfterSetReadOnlyIgnoresTheModeAndTracksNothing(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();
        var criteria = session.Query<Folio>().Where(FolioColumns.Title.Ne("none"));

        var writableCount = await criteria.Count(api);
        var readOnlyCount = await criteria.SetReadOnly(true).Count(api);

        await Assert.That(readOnlyCount).IsEqualTo(2L);
        await Assert.That(readOnlyCount).IsEqualTo(writableCount);
        await Assert.That(world.Texts[^1]).IsEqualTo(world.Texts[^2]);

        // Nothing was tracked: a writable read loads the row and owns it.
        var folio = await session.Get<Folio, int>(api, 1);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeScalarQueryAfterSetReadOnlyIgnoresTheModeAndTracksNothing(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        var count = await session
            .CreateSQLQuery($"SELECT count(*) FROM \"folios\"")
            .SetReadOnly(true)
            .UniqueResult<long>(api);
        var ids = await session
            .CreateSQLQuery($"SELECT \"id\" FROM \"folios\"")
            .SetReadOnly(true)
            .List<int>(api);

        await Assert.That(count).IsEqualTo(2L);
        await Assert.That(ids).IsEquivalentTo([1, 2], CollectionOrdering.Matching);

        // Nothing was tracked: a writable read loads the row and owns it.
        var folio = await session.Get<Folio, int>(api, 1);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeSetReadOnlyReturnsTheQueryIsIgnoredByACommandAndIsRefusedOnceUsed(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld();
        await using var session = world.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT * FROM \"folios\"");

        await Assert.That(query.SetReadOnly(true)).IsSameReferenceAs(query);

        _ = query.AddEntity<Folio>();

        await Assert
            .That(() => query.SetReadOnly(false))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("already used");

        var command = session
            .CreateSQLQuery($"UPDATE \"folios\" SET \"title\" = 'renamed'")
            .SetReadOnly(true);

        await Assert.That(await command.ExecuteUpdate(api)).IsEqualTo(1);
        await Assert
            .That(() => command.SetReadOnly(true))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("already used");
    }
}
