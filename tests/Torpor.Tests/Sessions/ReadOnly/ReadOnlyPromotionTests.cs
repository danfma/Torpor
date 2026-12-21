using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// Promotion (ADR-0032, Decision 5): an explicit writable read that meets a read-only instance makes
/// it writable, with its current state as the baseline; an implicit load never does; and the mode
/// of a new row is the call's.
/// </summary>
public sealed class ReadOnlyPromotionTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetPromotesAReadOnlyInstanceWithItsCurrentStateAsTheBaseline(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "listed", version: 2);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var listed = await session.Get<Folio, int>(api, 1);

        listed!.Title = "lost";
        session.DefaultReadOnly = false;

        var edited = await session.Get<Folio, int>(api, 1);

        await Assert.That(edited).IsSameReferenceAs(listed);
        await Assert.That(session.IsReadOnly(edited!)).IsFalse();
        await Assert.That(session.IsDirty()).IsFalse();

        edited!.Title = "edited";
        await session.Flush(api);

        await Assert.That(world.WritesTo("UPDATE", "folios").Single()).Contains("\"version\" = $");
        await Assert.That(world.Binder.Calls).Contains("Add<String>(edited)");
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo("Add<Int32>(2)");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadUnderTheReadOnlyDefaultLeavesAWritableInstanceWritable(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();
        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = true;

        await Assert.That(await session.Get<Folio, int>(api, 1)).IsSameReferenceAs(folio);
        await Assert.That(await session.Query<Folio>().List(api)).Contains(folio!);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetOfAReadOnlyInstanceMarkedForDeletionAnswersNullAndPromotesNothing(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.Delete(folio!);
        session.DefaultReadOnly = false;

        await Assert.That(await session.Get<Folio, int>(api, 1)).IsNull();
        await Assert.That(session.IsReadOnly(folio!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetPromotesTheInstanceOnceItsLockVerifiedTheRow(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        await Assert
            .That(await session.Get<Folio, int>(api, 1, LockMode.Upgrade))
            .IsSameReferenceAs(folio);
        await Assert.That(world.Texts[^1]).EndsWith("FOR UPDATE");
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetWithForceIncrementsTheVersionOfTheInstanceAndThenPromotesIt(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one", version: 5);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        await Assert
            .That(await session.Get<Folio, int>(api, 1, LockMode.Force))
            .IsSameReferenceAs(folio);
        await Assert
            .That(world.WritesTo("UPDATE", "folios").Single())
            .IsEqualTo(
                "UPDATE \"folios\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3"
            );
        await Assert.That(folio!.Version).IsEqualTo(6);
        await Assert.That(session.IsReadOnly(folio)).IsFalse();

        // The snapshot was captured after the increment: the instance is clean at its new version.
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.Force)]
    [Arguments(SessionApi.Async, LockMode.Force)]
    public async Task AStaleRowOfAWritableLockedGetPromotesNothing(
        SessionApi api,
        LockMode lockMode
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = (await session.Get<Folio, int>(api, 1))!;

        // Changed elsewhere since it was read: the lock's verification finds no row of the version
        // read, and Force's version-only update affects none.
        world.WithFolio(1, "changed elsewhere", version: 2);
        world.Affected = 0;
        session.DefaultReadOnly = false;

        await Assert
            .That(async () => await session.Get<Folio, int>(api, 1, lockMode))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(folio.Version).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARootRowOfAWritableCriteriaPromotes(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, "two");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        var listed = await session.Query<Folio>().List(api);

        await Assert.That(listed[0]).IsSameReferenceAs(folio);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
        await Assert.That(session.IsReadOnly(listed[1])).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARootRowOfALockedCriteriaPromotes(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        var listed = await session.Query<Folio>().SetLockMode(LockMode.Upgrade).List(api);

        await Assert.That(listed.Single()).IsSameReferenceAs(folio);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStaleRowOfAWritableLockedQueryPromotesNothing(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await using var transaction = await session.Begin(api);
        var folio = (await session.Get<Folio, int>(api, 1))!;

        world.WithFolio(1, "changed elsewhere", version: 2);
        session.DefaultReadOnly = false;

        await Assert
            .That(async () => await session.Query<Folio>().SetLockMode(LockMode.Upgrade).List(api))
            .ThrowsExactly<StaleObjectStateException>();
        await Assert.That(session.IsReadOnly(folio)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowOfAWritableNativeQueryPromotes(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        session.DefaultReadOnly = false;

        var listed = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>()
            .List(api);

        await Assert.That(listed.Single()).IsSameReferenceAs(folio);
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFetchedCollectionRowOfAWritableCriteriaPromotes(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var leaf = await session.Get<Leaf, int>(api, 10);

        session.DefaultReadOnly = false;

        var folio = (await session.Query<Folio>().Fetch(FolioAssociations.Leaves).List(api))[0];

        await Assert.That(folio.Leaves.Single()).IsSameReferenceAs(leaf);
        await Assert.That(session.IsReadOnly(leaf!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFetchedReferenceTargetOfAWritableCriteriaPromotes(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one", binder: 7).WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var binder = await session.Get<Binder, int>(api, 7);

        session.DefaultReadOnly = false;

        var folio = (await session.Query<Folio>().Fetch(FolioAssociations.Binder).List(api))[0];

        await Assert.That(folio.Binder.Target).IsSameReferenceAs(binder);
        await Assert.That(session.IsReadOnly(binder!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGetWithAnAssociationPromotesItsRootAndNotTheMembersItInitializes(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "tracked")
            .WithFolio(2, "read")
            .WithLeaf(10, 1)
            .WithLeaf(20, 2);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var tracked = await session.Get<Folio, int>(api, 1);
        var trackedLeaf = await session.Get<Leaf, int>(api, 10);
        var readLeaf = await session.Get<Leaf, int>(api, 20);

        session.DefaultReadOnly = false;

        var hit = await session.Get<Folio, int>(api, 1, FolioAssociations.Leaves);
        var miss = await session.Get<Folio, int>(api, 2, FolioAssociations.Leaves);

        await Assert.That(hit).IsSameReferenceAs(tracked);
        await Assert.That(hit!.Leaves.Single()).IsSameReferenceAs(trackedLeaf);
        await Assert.That(miss!.Leaves.Single()).IsSameReferenceAs(readLeaf);
        await Assert.That(session.IsReadOnly(hit)).IsFalse();
        await Assert.That(session.IsReadOnly(miss)).IsFalse();
        await Assert.That(session.IsReadOnly(trackedLeaf!)).IsTrue();
        await Assert.That(session.IsReadOnly(readLeaf!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInitializedOrBatchedCollectionLoadPromotesNoMemberItMeets(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one")
            .WithFolio(2, "two")
            .WithLeaf(10, 1)
            .WithLeaf(20, 2);
        await using var session = world.Factory.OpenSession();
        var first = await session.Get<Folio, int>(api, 1);
        var second = await session.Get<Folio, int>(api, 2);

        session.DefaultReadOnly = true;

        var initialized = await session.Get<Leaf, int>(api, 10);
        var batched = await session.Get<Leaf, int>(api, 20);

        session.DefaultReadOnly = false;

        await session.Initialize(api, first!.Leaves);

        await Assert.That(LazyCollections.IsInitialized(second!.Leaves)).IsTrue();
        await Assert.That(first.Leaves.Single()).IsSameReferenceAs(initialized);
        await Assert.That(second.Leaves.Single()).IsSameReferenceAs(batched);
        await Assert.That(session.IsReadOnly(initialized!)).IsTrue();
        await Assert.That(session.IsReadOnly(batched!)).IsTrue();
    }

    [Test]
    public async Task TheFirstReadOfALazyCollectionPromotesNoMemberAndReadsTheOthersInTheDefault()
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithLeaf(10, 1).WithLeaf(11, 1);
        using var session = world.Factory.OpenSession();
        var folio = session.Get<Folio, int>(1)!;

        session.DefaultReadOnly = true;

        var tracked = session.Get<Leaf, int>(10)!;

        session.DefaultReadOnly = false;

        // A lazy read is synchronous only: the bag loads on its first read.
        var leaves = folio.Leaves.ToArray();

        await Assert.That(leaves[0]).IsSameReferenceAs(tracked);
        await Assert.That(session.IsReadOnly(tracked)).IsTrue();
        await Assert.That(session.IsReadOnly(leaves[1])).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingTheAssociationsOfOwnersPromotesNoTargetOrMemberItMeets(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();
        var folio = (await session.Get<Folio, int>(api, 1))!;

        session.DefaultReadOnly = true;

        var binder = await session.Get<Binder, int>(api, 7);
        var leaf = await session.Get<Leaf, int>(api, 10);

        session.DefaultReadOnly = false;

        await session.Initialize(api, folio, FolioAssociations.Binder);
        await session.Initialize(api, [folio], FolioAssociations.Leaves);

        await Assert.That(folio.Binder.Target).IsSameReferenceAs(binder);
        await Assert.That(folio.Leaves.Single()).IsSameReferenceAs(leaf);
        await Assert.That(session.IsReadOnly(binder!)).IsTrue();
        await Assert.That(session.IsReadOnly(leaf!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARefreshingPromotionVerifiesThenRefreshesThenCapturesTheRefreshedRow(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld().WithFolio(1, "listed");
        var log = PersistenceLog.Start();
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        world.WithFolio(1, "current");
        session.DefaultReadOnly = false;

        await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>(EntityRefresh.Full)
            .List(api);

        await Assert.That(log).Count().IsEqualTo(2);
        await Assert.That(log[0]).IsEqualTo("Refresh 1");
        await Assert.That(log[1]).IsEqualTo("Capture 1");
        await Assert.That(folio!.Title).IsEqualTo("current");
        await Assert.That(session.IsReadOnly(folio)).IsFalse();
        // The snapshot was captured from the refreshed members: nothing to write.
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APromotionInAStagedCallThatFailsIsKept(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = await session.Get<Folio, int>(api, 1);

        // A NULL title fails the hydration of the second row, after the first one was promoted.
        world.WithFolio(2, null);
        session.DefaultReadOnly = false;

        await Assert
            .That(async () => await session.Query<Folio>().List(api))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Column title of folios is NULL");
        await Assert.That(session.IsReadOnly(folio!)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStagedCallPublishesItsRowsReadOnlyAndAFailedOneLeavesNoEntry(SessionApi api)
    {
        var world = new ReadOnlyWorld().WithFolio(1, "one").WithFolio(2, null);
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        await Assert.That(async () => await session.Query<Folio>().List(api)).Throws<Exception>();

        world.WithFolio(2, "two");

        var statements = world.Texts.Count;
        var folio = await session.Get<Folio, int>(api, 1);

        await Assert.That(world.Texts.Count).IsEqualTo(statements + 1);

        var listed = await session.Query<Folio>().List(api);

        await Assert.That(listed[0]).IsSameReferenceAs(folio);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryRowOfAQueryUnderTheReadOnlyDefaultIsReadOnly(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithFolio(2, "two")
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var listed = await session
            .Query<Folio>()
            .Fetch(FolioAssociations.Leaves)
            .Fetch(FolioAssociations.Binder)
            .List(api);
        var native = await session
            .CreateSQLQuery($"SELECT * FROM \"folios\"")
            .AddEntity<Folio>()
            .List(api);

        var first = listed.Single(folio => folio.Id == 1);

        await Assert.That(native).IsEquivalentTo(listed, CollectionOrdering.Any);
        await Assert.That(listed.All(session.IsReadOnly)).IsTrue();
        await Assert.That(session.IsReadOnly(first.Leaves.Single())).IsTrue();
        await Assert.That(session.IsReadOnly(first.Binder.Target!)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryImplicitLoadUnderTheReadOnlyDefaultIsReadOnly(SessionApi api)
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithFolio(2, "two")
            .WithFolio(3, "three")
            .WithLeaf(10, 1)
            .WithLeaf(20, 2)
            .WithLeaf(30, 3)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();
        var first = await session.Get<Folio, int>(api, 1);
        var second = await session.Get<Folio, int>(api, 2);

        session.DefaultReadOnly = true;

        await session.Initialize(api, first!.Leaves);
        await session.Initialize(api, first, FolioAssociations.Binder);

        var third = (await session.Get<Folio, int>(api, 3, FolioAssociations.Leaves))!;

        await Assert.That(session.IsReadOnly(first)).IsFalse();
        await Assert.That(session.IsReadOnly(first.Leaves.Single())).IsTrue();
        await Assert.That(session.IsReadOnly(second!.Leaves.Single())).IsTrue();
        await Assert.That(session.IsReadOnly(first.Binder.Target!)).IsTrue();
        await Assert.That(session.IsReadOnly(third)).IsTrue();
        await Assert.That(session.IsReadOnly(third.Leaves.Single())).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReferenceInitializedAfterAReadOnlyQueryTakesTheSessionsDefault(
        SessionApi api
    )
    {
        var world = new ReadOnlyWorld()
            .WithFolio(1, "one", binder: 7)
            .WithLeaf(10, 1)
            .WithBinder(7, "seven");
        await using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var folio = (await session.Query<Folio>().List(api)).Single();

        session.DefaultReadOnly = false;

        await session.Initialize(api, folio, FolioAssociations.Binder);
        await session.Initialize(api, folio.Leaves);

        await Assert.That(session.IsReadOnly(folio)).IsTrue();
        await Assert.That(session.IsReadOnly(folio.Binder.Target!)).IsFalse();
        await Assert.That(session.IsReadOnly(folio.Leaves.Single())).IsFalse();
    }
}
