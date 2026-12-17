using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.ReadOnly;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Collections and references on entities read through a stateless session (ADR-0033, Decision 5):
/// unfetched collections carry detached uninitialized bags that refuse loading with Decision 9's
/// message, fetched collections come back initialized and read-only, both can rebind into a tracked
/// session, and many-to-one references hold unloaded keys and may be fetched per association
/// without session caching.
/// </summary>
public sealed class StatelessCollectionAndReferenceTests
{
    [Test]
    public async Task HydratedCollectionsCarryDetachedBagsThatThrowDecision9LazyInitializationException()
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((42, "c42", 1, null));

        await using var session = world.Open();
        var crate = session.Get<Crate, int>(42)!;

        await Assert.That(LazyCollections.IsInitialized(crate.Slats)).IsFalse();
        await Assert.That(crate.Slats.IsReadOnly).IsTrue();

        var fromCount = await Assert
            .That(() => crate.Slats.Count)
            .Throws<LazyInitializationException>();
        await Assert.That(() => crate.Slats[0]).Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats[0] = new Slat(1, "s"))
            .Throws<LazyInitializationException>();
        await Assert.That(() => crate.Slats.GetEnumerator()).Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.Contains(new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.IndexOf(new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.CopyTo(new Slat[1], 0))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.Add(new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.Insert(0, new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.Remove(new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert.That(() => crate.Slats.RemoveAt(0)).Throws<LazyInitializationException>();
        await Assert.That(() => crate.Slats.Clear()).Throws<LazyInitializationException>();
        await Assert
            .That(() => ((IPersistentCollection)crate.Slats).Initialize())
            .Throws<LazyInitializationException>();
        await Assert
            .That(async () => await ((IPersistentCollection)crate.Slats).InitializeAsync(default))
            .Throws<LazyInitializationException>();

        await Assert
            .That(fromCount!.Message)
            .Contains("stateless session, which never loads collections lazily");
        await Assert.That(fromCount.TargetType).IsEqualTo(typeof(Slat));
        await Assert.That(fromCount.Collection).IsEqualTo("_slats");
        await Assert.That(fromCount.OwnerType).IsEqualTo(typeof(Crate));
        await Assert.That(fromCount.Identifier).IsEqualTo(42);
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task HydratedReferencesHoldUnloadedKeysOrStayEmptyAndNeverLazyLoad(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "with-depot", 1, 77), (2, "without-depot", 1, null));

        await using var session = world.Open();
        var crates = await session.Query<Crate>().List(api);

        await Assert.That(crates[0].Depot.IsLoaded).IsFalse();
        await Assert.That(crates[0].Depot.HasValue).IsTrue();
        await Assert.That(crates[0].Depot.Key).IsEqualTo(77);
        await Assert.That(() => crates[0].Depot.Target).Throws<InvalidOperationException>();

        await Assert.That(crates[1].Depot.IsLoaded).IsFalse();
        await Assert.That(crates[1].Depot.HasValue).IsFalse();
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ATrackedSessionCanRebindACrateReadByAStatelessSessionWithoutError()
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "from-stateless", 1, null));
        world.ReturnsNoRows("id", "label", "crate_id");

        Crate crate;
        await using (var stateless = world.Open())
        {
            crate = stateless.Get<Crate, int>(1)!;
        }

        using var tracked = world.Factory.OpenSession();

        var syncInitializeFailure = await Assert
            .That(() => tracked.Initialize(crate.Slats))
            .Throws<ArgumentException>();
        await Assert.That(syncInitializeFailure!.Message).Contains("belongs to another session");

        var asyncInitializeFailure = await Assert
            .That(async () => await tracked.InitializeAsync(crate.Slats))
            .Throws<ArgumentException>();
        await Assert.That(asyncInitializeFailure!.Message).Contains("belongs to another session");

        tracked.Delete(crate);
        tracked.Flush();

        await Assert.That(LazyCollections.IsInitialized(crate.Slats)).IsTrue();
        await Assert
            .That(world.Texts)
            .Contains(
                "SELECT \"id\", \"label\", \"crate_id\" FROM \"slats\" WHERE \"crate_id\" = $1"
            );
        await Assert
            .That(world.Texts)
            .Contains("DELETE FROM \"crates\" WHERE \"id\" = $1 AND \"version\" = $2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchLoadsReferencesOncePerDistinctKeyWithinCallAndAllocatesFreshOnNextCall(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        // First call: crates 1 and 2 share depot 10, crate 3 references depot 20, crate 4 is null.
        world.ReturnsCrates(
            (1, "c1", 1, 10),
            (2, "c2", 1, 10),
            (3, "c3", 1, 20),
            (4, "c4", 1, null)
        );
        world.ReturnsDepots((10, "North"), (20, "South"));

        // Second call: single distinct depot key uses SelectById and creates a new instance.
        world.ReturnsCrates((5, "c5", 1, 10));
        world.ReturnsDepots((10, "North"));

        await using var session = world.Open();

        var firstBatch = await session.Query<Crate>().Fetch(CrateAssociations.Depot).List(api);

        await Assert.That(firstBatch).Count().IsEqualTo(4);
        await Assert.That(firstBatch[0].Depot.IsLoaded).IsTrue();
        await Assert.That(firstBatch[1].Depot.IsLoaded).IsTrue();
        await Assert.That(firstBatch[0].Depot.Target).IsSameReferenceAs(firstBatch[1].Depot.Target);
        await Assert.That(firstBatch[2].Depot.Target.Name).IsEqualTo("South");
        await Assert.That(firstBatch[3].Depot.IsLoaded).IsFalse();
        await Assert.That(firstBatch[3].Depot.HasValue).IsFalse();
        await Assert.That(world.Texts[1]).Contains("= ANY(");

        var secondBatch = await session.Query<Crate>().Fetch(CrateAssociations.Depot).List(api);

        await Assert
            .That(secondBatch[0].Depot.Target)
            .IsNotSameReferenceAs(firstBatch[0].Depot.Target);
        await Assert.That(world.Texts[3]).Contains("WHERE \"id\" = $1");
        await Assert.That(world.Texts[3]).DoesNotContain("ANY");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchSendsNoSecondaryQueryWhenAllReferenceKeysAreNull(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "c1", 1, null), (2, "c2", 1, null));

        await using var session = world.Open();
        var crates = await session.Query<Crate>().Fetch(CrateAssociations.Depot).List(api);

        await Assert.That(crates).Count().IsEqualTo(2);
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchWithDanglingKeyThrowsObjectNotFoundAndDoesNotMutateOtherOwners(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        var hydrated = PersistenceLog.CaptureHydrated();

        world.ReturnsCrates((1, "c1", 1, 10), (2, "c2", 1, 999));
        world.ReturnsDepots((10, "North"));

        await using var session = world.Open();
        List<Crate>? captured = null;

        var query = session.Query<Crate>().Fetch(CrateAssociations.Depot);

        var failure = await Assert
            .That(async () => captured = [.. await query.List(api)])
            .Throws<ObjectNotFoundException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Depot));
        await Assert.That(failure.Identifier).IsEqualTo(999);
        await Assert.That(captured).IsNull();
        await Assert.That(world.Texts).Count().IsEqualTo(2);

        await Assert.That(hydrated).Count().IsEqualTo(2);
        var firstOwner = (Crate)hydrated[0];
        var secondOwner = (Crate)hydrated[1];

        await Assert.That(firstOwner.Depot.IsLoaded).IsFalse();
        await Assert.That(firstOwner.Depot.HasValue).IsTrue();
        await Assert.That(firstOwner.Depot.Key).IsEqualTo(10);
        await Assert.That(secondOwner.Depot.IsLoaded).IsFalse();
        await Assert.That(secondOwner.Depot.Key).IsEqualTo(999);

        var shipmentHydrated = PersistenceLog.CaptureHydrated();

        world.ReturnsShipments((7, "SHP-7", 10, 999));
        world.ReturnsDepots((10, "Hub"));
        world.ReturnsNoRows("id", "name");

        await Assert
            .That(async () =>
                await session
                    .Query<Shipment>()
                    .Fetch(ShipmentAssociations.Origin)
                    .Fetch(ShipmentAssociations.Destination)
                    .List(api)
            )
            .Throws<ObjectNotFoundException>();

        await Assert.That(shipmentHydrated).Count().IsEqualTo(1);
        var shipment = (Shipment)shipmentHydrated[0];

        await Assert.That(shipment.Origin.IsLoaded).IsFalse();
        await Assert.That(shipment.Origin.Key).IsEqualTo(10);
        await Assert.That(shipment.Destination.IsLoaded).IsFalse();
        await Assert.That(shipment.Destination.Key).IsEqualTo(999);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoReferenceFetchesToTheSameTargetTypeProduceDistinctInstancesAcrossAssociations(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsShipments((1, "SHP-1", 10, 10));
        world.ReturnsDepots((10, "Hub"));
        world.ReturnsDepots((10, "Hub"));

        await using var session = world.Open();
        var shipment = await session
            .Query<Shipment>()
            .Fetch(ShipmentAssociations.Origin)
            .Fetch(ShipmentAssociations.Destination)
            .UniqueResult(api);

        await Assert.That(shipment).IsNotNull();
        await Assert.That(shipment!.Origin.IsLoaded).IsTrue();
        await Assert.That(shipment.Destination.IsLoaded).IsTrue();
        await Assert.That(shipment.Origin.Target).IsNotSameReferenceAs(shipment.Destination.Target);
        await Assert.That(world.Texts).Count().IsEqualTo(3);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchLoadsCollectionReadOnlyForSingleParentAndLinksInverseOwner(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((42, "c42", 1, null));
        world.ReturnsSlats((10, "first", 42), (11, "second", 42));

        await using var session = world.Open();
        var crates = await session.Query<Crate>().Fetch(CrateAssociations.Slats).List(api);

        await Assert.That(crates).Count().IsEqualTo(1);

        var crate = crates[0];
        var bag = (PersistentBag<Slat>)crate.Slats;

        await Assert.That(world.Texts).Count().IsEqualTo(2);
        await Assert.That(world.Texts[1]).Contains("WHERE \"crate_id\" = $1");
        await Assert.That(world.Texts[1]).DoesNotContain("ANY");
        await Assert.That(LazyCollections.IsInitialized(crate.Slats)).IsTrue();
        await Assert.That(crate.Slats.IsReadOnly).IsTrue();
        await Assert.That(bag.Modified).IsFalse();
        await Assert.That(bag.Snapshot().IsEmpty).IsTrue();
        await Assert.That(crate.Slats.Count).IsEqualTo(2);
        await Assert.That(crate.Slats[0].Label).IsEqualTo("first");
        await Assert.That(crate.Slats[1].Label).IsEqualTo("second");
        await Assert.That(crate.Slats.Select(slat => slat.Id).SequenceEqual([10, 11])).IsTrue();
        await Assert.That(crate.Slats.Contains(crate.Slats[1])).IsTrue();
        await Assert.That(crate.Slats.IndexOf(crate.Slats[1])).IsEqualTo(1);

        var copied = new Slat[2];

        crate.Slats.CopyTo(copied, 0);
        await Assert.That(copied[0]).IsSameReferenceAs(crate.Slats[0]);
        await Assert.That(copied[1]).IsSameReferenceAs(crate.Slats[1]);

        await Assert.That(crate.Slats[0].Crate.IsLoaded).IsTrue();
        await Assert.That(crate.Slats[0].Crate.Target).IsSameReferenceAs(crate);
        await Assert.That(crate.Slats[1].Crate.IsLoaded).IsTrue();
        await Assert.That(crate.Slats[1].Crate.Target).IsSameReferenceAs(crate);

        await AssertCollectionReadOnly(
            crate.Slats,
            nameof(Crate),
            "42",
            nameof(Slat),
            "_slats",
            existing: crate.Slats[0],
            replacement: new Slat(99, "new")
        );
        await Assert.That(crate.Slats.Count).IsEqualTo(2);
        await Assert.That(bag.Modified).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchBatchesMultipleOwnersAndInitializesEmptyFetchedCollectionsReadOnly(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        await using var session = world.Open();
        var query = session.Query<Crate>().Fetch(CrateAssociations.Slats);

        world.ReturnsCount(3);
        await Assert.That(await query.Count(api)).IsEqualTo(3L);
        await Assert.That(world.Texts).Count().IsEqualTo(1);

        world.ReturnsCrates((1, "c1", 1, null), (2, "c2-empty", 1, null), (3, "c3", 1, null));
        world.ReturnsSlats((10, "a", 1), (11, "b", 3), (12, "c", 1));

        var crates = await query.List(api);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(world.Texts[2]).Contains("= ANY($1)");
        await Assert.That(crates[0].Slats.Select(slat => slat.Id).SequenceEqual([10, 12])).IsTrue();
        await Assert.That(crates[1].Slats).IsEmpty();
        await Assert.That(LazyCollections.IsInitialized(crates[1].Slats)).IsTrue();
        await Assert.That(crates[1].Slats.IsReadOnly).IsTrue();
        await Assert.That(crates[2].Slats.Select(slat => slat.Id).SequenceEqual([11])).IsTrue();

        await AssertCollectionReadOnly(
            crates[1].Slats,
            nameof(Crate),
            "2",
            nameof(Slat),
            "_slats",
            existing: null,
            replacement: new Slat(77, "extra")
        );

        // Zero parents sends no secondary statement.
        world.ReturnsNoRows("id", "title", "version", "depot_id");
        var empty = await query.List(api);

        await Assert.That(empty).IsEmpty();
        await Assert.That(world.Texts).Count().IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchLoadsKeyOwningCollectionReadOnlyWhileChildInsertStaysRefused(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        // Single dock uses scalar select without dock_id column.
        world.ReturnsDocks((5, "North Dock"));
        world.ReturnsCargo((100, "pallet-a"));

        // Two docks use array select with trailing dock_id column.
        world.ReturnsDocks((5, "North Dock"), (6, "South Dock"));
        world.ReturnsCargoWithOwner((100, "pallet-a", 5), (101, "pallet-b", 6));

        await using var session = world.Open();

        var single = await session.Query<Dock>().Fetch(DockAssociations.Cargo).UniqueResult(api);

        await Assert.That(single).IsNotNull();
        await Assert.That(LazyCollections.IsInitialized(single!.Cargo)).IsTrue();
        await Assert.That(single.Cargo.IsReadOnly).IsTrue();
        await Assert
            .That(single.Cargo.Select(cargo => cargo.Note).SequenceEqual(["pallet-a"]))
            .IsTrue();

        await AssertCollectionReadOnly(
            single.Cargo,
            nameof(Dock),
            "5",
            nameof(Cargo),
            "_cargo",
            existing: single.Cargo[0],
            replacement: new Cargo(102, "extra")
        );

        await Assert
            .That(async () => await session.Insert(api, single.Cargo[0]))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");

        var several = await session.Query<Dock>().Fetch(DockAssociations.Cargo).List(api);

        await Assert.That(several).Count().IsEqualTo(2);
        await Assert.That(several[0].Cargo.Select(cargo => cargo.Id).SequenceEqual([100])).IsTrue();
        await Assert.That(several[1].Cargo.Select(cargo => cargo.Id).SequenceEqual([101])).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CombinedReferenceAndCollectionFetchRejectsAtomicallyWhenEitherFailsAndRefreshLeavesFetchedCollectionIntact(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        var hydrated = PersistenceLog.CaptureHydrated();

        world.ReturnsCrates((1, "c1", 1, 999));
        world.ReturnsNoRows("id", "name");

        await using var session = world.Open();

        await Assert
            .That(async () =>
                await session
                    .Query<Crate>()
                    .Fetch(CrateAssociations.Depot)
                    .Fetch(CrateAssociations.Slats)
                    .List(api)
            )
            .Throws<ObjectNotFoundException>();

        await Assert.That(hydrated).Count().IsEqualTo(1);
        await Assert.That(LazyCollections.IsInitialized(((Crate)hydrated[0]).Slats)).IsFalse();

        // Reverse order (collection before failing reference): collection still stays uninitialized.
        var reverseHydrated = PersistenceLog.CaptureHydrated();

        world.ReturnsCrates((2, "c2", 1, 999));
        world.ReturnsSlats((51, "s51", 2));
        world.ReturnsNoRows("id", "name");

        await Assert
            .That(async () =>
                await session
                    .Query<Crate>()
                    .Fetch(CrateAssociations.Slats)
                    .Fetch(CrateAssociations.Depot)
                    .List(api)
            )
            .Throws<ObjectNotFoundException>();

        await Assert.That(reverseHydrated).Count().IsEqualTo(1);
        await Assert
            .That(LazyCollections.IsInitialized(((Crate)reverseHydrated[0]).Slats))
            .IsFalse();

        // Both succeed together, then Refresh leaves the fetched read-only collection untouched.
        world.ReturnsCrates((1, "c1", 1, 10));
        world.ReturnsDepots((10, "Hub"));
        world.ReturnsSlats((50, "s50", 1));

        var loaded = (
            await session
                .Query<Crate>()
                .Fetch(CrateAssociations.Depot)
                .Fetch(CrateAssociations.Slats)
                .UniqueResult(api)
        )!;

        await Assert.That(loaded.Depot.IsLoaded).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(loaded.Slats)).IsTrue();

        world.ReturnsCrates((1, "refreshed", 2, 10));
        await session.Refresh(api, loaded);

        await Assert.That(loaded.Title).IsEqualTo("refreshed");
        await Assert.That(loaded.Version).IsEqualTo(2);
        await Assert.That(LazyCollections.IsInitialized(loaded.Slats)).IsTrue();
        await Assert.That(loaded.Slats.IsReadOnly).IsTrue();
        await Assert.That(loaded.Slats.Single().Label).IsEqualTo("s50");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaCollectionFetchEnforcesTenantAndArrayErrorsAndFollowsDecision3DriverFailures(
        SessionApi api
    )
    {
        // Global session refuses tenanted query and collection fetch before root SQL runs.
        var tenantedWorld = new StatelessWorld(tenanted: true);

        await using (var global = tenantedWorld.OpenGlobal())
        {
            await Assert
                .That(async () =>
                    await global
                        .Query<TenantBasket>()
                        .Fetch(TenantBasketAssociations.Items)
                        .List(api)
                )
                .Throws<InvalidOperationException>();

            await Assert.That(tenantedWorld.Texts).IsEmpty();
        }

        // Tenant session binds tenant predicate on scalar and array collection fetches and rejects foreign child rows.
        await using (var tenantedSession = tenantedWorld.Open())
        {
            tenantedWorld.ReturnsTenantBaskets((1, StatelessWorld.Tenant, null));
            tenantedWorld.ReturnsTenantItems((10, StatelessWorld.Tenant, 1));

            var single = (
                await tenantedSession
                    .Query<TenantBasket>()
                    .Fetch(TenantBasketAssociations.Items)
                    .UniqueResult(api)
            )!;

            await Assert.That(tenantedWorld.Texts[1]).Contains("\"tenant_id\" = $2");
            await Assert.That(single.Items.Single().Id).IsEqualTo(10);

            tenantedWorld.ReturnsTenantBaskets(
                (1, StatelessWorld.Tenant, null),
                (2, StatelessWorld.Tenant, null)
            );
            tenantedWorld.ReturnsTenantItems(
                (10, StatelessWorld.Tenant, 1),
                (20, StatelessWorld.Foreign, 2)
            );

            var hydrated = PersistenceLog.CaptureHydrated();

            await Assert
                .That(async () =>
                    await tenantedSession
                        .Query<TenantBasket>()
                        .Fetch(TenantBasketAssociations.Items)
                        .List(api)
                )
                .Throws<TenantMismatchException>();

            await Assert
                .That(
                    hydrated
                        .OfType<TenantBasket>()
                        .All(basket => !LazyCollections.IsInitialized(basket.Items))
                )
                .IsTrue();
        }

        // Array-binding failure before first row translates to InvalidOperationException.
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "c1", 1, null), (2, "c2", 1, null));
        world.AfterSend = () =>
            world.Driver.ExecuteFailure = () => new NotSupportedException("arrays unsupported");

        await using (var session = world.Open())
        {
            await Assert
                .That(async () =>
                    await session.Query<Crate>().Fetch(CrateAssociations.Slats).List(api)
                )
                .Throws<InvalidOperationException>()
                .WithMessageContaining("array parameter");
        }

        // Driver failure during collection fetch follows Decision 3 across all transaction places.
        foreach (var place in Enum.GetValues<StatelessPlace>())
        {
            var failureWorld = new StatelessWorld();

            await using var scene = await StatelessScene.Open(failureWorld, place, api);

            failureWorld.ReturnsCrates((1, "c1", 1, null));
            failureWorld.AfterSend = () =>
                failureWorld.Driver.ExecuteFailure = StatelessWorld.Unknown;

            await Assert
                .That(async () =>
                    await scene.Session.Query<Crate>().Fetch(CrateAssociations.Slats).List(api)
                )
                .Throws<TimeoutException>();

            failureWorld.Driver.ExecuteFailure = null;

            switch (place)
            {
                case StatelessPlace.Outside:
                    await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);

                    break;
                case StatelessPlace.OwnTransaction:
                    await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
                    await Assert
                        .That(async () => await scene.Transaction!.Commit(api))
                        .Throws<InvalidOperationException>()
                        .WithMessageContaining("rollback-only");
                    await scene.Transaction!.Rollback(api);

                    break;
                case StatelessPlace.Supplied:
                    await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);

                    break;
            }
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TrackedSessionReceivingAStatelessFetchedInstanceFollowsForeignBagRules(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "for-delete", 1, null), (2, "for-add", 1, null));
        world.ReturnsSlats((10, "s10", 1), (20, "s20", 2));

        IList<Crate> fetched;
        await using (var stateless = world.Open())
        {
            fetched = await stateless.Query<Crate>().Fetch(CrateAssociations.Slats).List(api);
        }

        var forDelete = fetched[0];
        var forAdd = fetched[1];

        using (var tracked = world.Factory.OpenSession())
        {
            await Assert
                .That(() => tracked.Initialize(forDelete.Slats))
                .Throws<ArgumentException>()
                .WithMessageContaining("belongs to another session");
            await Assert
                .That(async () => await tracked.InitializeAsync(forDelete.Slats))
                .Throws<ArgumentException>()
                .WithMessageContaining("belongs to another session");
            await Assert
                .That(() => tracked.Initialize(forDelete, CrateAssociations.Slats))
                .Throws<ArgumentException>()
                .WithMessageContaining("not tracked");
            await Assert
                .That(async () => await tracked.InitializeAsync(forDelete, CrateAssociations.Slats))
                .Throws<ArgumentException>()
                .WithMessageContaining("not tracked");

            await Assert.That(forDelete.Slats.IsReadOnly).IsTrue();

            // Delete uninitializes the fetched bag via AdoptUnseen and reloads DB children by owner key.
            world.ReturnsSlats((10, "db-slat", 1));
            tracked.Delete(forDelete);

            await Assert.That(LazyCollections.IsInitialized(forDelete.Slats)).IsFalse();

            await tracked.Flush(api);

            await Assert.That(LazyCollections.IsInitialized(forDelete.Slats)).IsTrue();
            await Assert.That(forDelete.Slats.IsReadOnly).IsFalse();
            await Assert
                .That(world.Texts)
                .Contains(
                    "SELECT \"id\", \"label\", \"crate_id\" FROM \"slats\" WHERE \"crate_id\" = $1"
                );
            await Assert.That(world.Texts).Contains("DELETE FROM \"slats\" WHERE \"id\" = $1");
            await Assert
                .That(world.Texts)
                .Contains("DELETE FROM \"crates\" WHERE \"id\" = $1 AND \"version\" = $2");
        }

        using (var trackedAdd = world.Factory.OpenSession())
        {
            var beforeAddTexts = world.Texts.Count;

            // Add rebinds into a new writable bag over the fetched members and cascades Persist on flush.
            trackedAdd.Add(forAdd);

            await Assert.That(LazyCollections.IsInitialized(forAdd.Slats)).IsTrue();
            await Assert.That(forAdd.Slats.IsReadOnly).IsFalse();

            var addedSlat = new Slat(21, "added-after-rebind");

            forAdd.Add(addedSlat);
            await trackedAdd.Flush(api);

            var writtenTexts = world.Texts.Skip(beforeAddTexts).ToArray();

            await Assert
                .That(writtenTexts)
                .Contains(
                    "INSERT INTO \"crates\" (\"id\", \"title\", \"version\", \"depot_id\") VALUES ($1, $2, $3, $4)"
                );
            await Assert
                .That(
                    writtenTexts.Count(text =>
                        text.StartsWith("INSERT INTO \"slats\"", StringComparison.Ordinal)
                    )
                )
                .IsEqualTo(2);

            // Removing a member after Add+Flush produces the orphan DELETE.
            var beforeRemoveTexts = world.Texts.Count;

            forAdd.Slats.Remove(addedSlat);
            await trackedAdd.Flush(api);

            var removedTexts = world.Texts.Skip(beforeRemoveTexts).ToArray();

            await Assert.That(removedTexts).Contains("DELETE FROM \"slats\" WHERE \"id\" = $1");
        }

        // Rejected tenant Add leaves a stateless-fetched read-only bag untouched and still read-only.
        var tenantedWorld = new StatelessWorld(tenanted: true);

        tenantedWorld.ReturnsTenantBaskets((1, StatelessWorld.Tenant, null));
        tenantedWorld.ReturnsTenantItems((10, StatelessWorld.Tenant, 1));

        TenantBasket basket;
        await using (var stateless = tenantedWorld.Open())
        {
            basket = (
                await stateless
                    .Query<TenantBasket>()
                    .Fetch(TenantBasketAssociations.Items)
                    .UniqueResult(api)
            )!;
        }

        using var otherTenantSession = tenantedWorld.Factory.OpenSession(
            TenantIdentifier.From(StatelessWorld.Foreign)
        );

        await Assert.That(() => otherTenantSession.Add(basket)).Throws<TenantMismatchException>();

        var itemList = (IList<TenantItem>)basket.Items;

        await Assert.That(LazyCollections.IsInitialized(basket.Items)).IsTrue();
        await Assert.That(itemList.IsReadOnly).IsTrue();
        await Assert
            .That(() => itemList.Add(TenantItem.Create(99, StatelessWorld.Tenant)))
            .Throws<NotSupportedException>()
            .WithMessageContaining("stateless session, which never writes collection changes");
    }

    [Test]
    public async Task FetchValidatesForgedDescriptorsWithArgumentException()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        var outOfRange = OneToManyAssociation<Crate, Slat>.Generated(
            CratePersistence.CriteriaShape,
            9,
            "_slats"
        );
        var foreignShape = OneToManyAssociation<Crate, Slat>.Generated(
            SlatPersistence.CriteriaShape,
            0,
            "_slats"
        );

        await Assert
            .That(() => session.Query<Crate>().Fetch(outOfRange))
            .Throws<ArgumentException>();
        await Assert
            .That(() => session.Query<Crate>().Fetch(foreignShape))
            .Throws<ArgumentException>();
        await Assert
            .That(() => session.Query<Crate>().Fetch(null!))
            .Throws<ArgumentNullException>();
        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    public async Task ReadOnlyBaseLoaderRefusesMutationsEvenWithoutCustomMessage()
    {
        var crate = new Crate(7, "read-only");
        var existing = new Slat(1, "s1");
        var extra = new Slat(2, "s2");
        var bag = new PersistentBag<Slat>(crate, new BaseReadOnlyLoader(), [existing], false);

        await Assert.That(bag.IsReadOnly).IsTrue();
        await Assert.That(() => bag.Add(extra)).Throws<NotSupportedException>();
        await Assert.That(() => bag.Insert(0, extra)).Throws<NotSupportedException>();
        await Assert.That(() => bag.Remove(existing)).Throws<NotSupportedException>();
        await Assert.That(() => bag.RemoveAt(0)).Throws<NotSupportedException>();
        await Assert.That(() => bag.Clear()).Throws<NotSupportedException>();
        await Assert.That(() => bag[0] = extra).Throws<NotSupportedException>();
        await Assert.That(bag).Count().IsEqualTo(1);
    }

    [Test]
    public async Task StatelessCollectionLookupOnTrackedLoadersThrowsAccurateMessage()
    {
        var associations = EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Slat),
                    "crate_id",
                    Cascade.None,
                    "_slats",
                    BatchSize.One,
                    CollectionFieldReader.For<Crate, Slat>(static crate => crate.Slats)
                ),
            ]
        );
        var loaders = AssociationLoaders.For(NoLoaderSession.Instance, typeof(Crate), associations);

        var failure = await Assert
            .That(() => loaders.StatelessCollection<Slat>(0))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("tracked session");
        await Assert.That(failure.Message).DoesNotContain("belong to no session");

        var unsupportedStateless = AssociationLoaders.Stateless(
            typeof(Crate),
            associations,
            support: null
        );

        var missingCollection = await Assert
            .That(() => unsupportedStateless.Collection<Slat>(0))
            .Throws<InvalidOperationException>();
        var missingStatelessCollection = await Assert
            .That(() => unsupportedStateless.StatelessCollection<Slat>(0))
            .Throws<InvalidOperationException>();

        await Assert.That(missingCollection!.Message).Contains("stateless session");
        await Assert.That(missingCollection.Message).DoesNotContain("belong to no session");
        await Assert.That(missingStatelessCollection!.Message).Contains("stateless session");
        await Assert
            .That(missingStatelessCollection.Message)
            .DoesNotContain("belong to no session");
    }

    private static async ValueTask AssertCollectionReadOnly<TChild>(
        IList<TChild> collection,
        string ownerType,
        string ownerId,
        string childType,
        string fieldName,
        TChild? existing,
        TChild replacement
    )
        where TChild : class
    {
        Action[] mutations =
        [
            () => collection.Add(replacement),
            () => collection.Insert(0, replacement),
            () => collection.Remove(existing ?? replacement),
            () => collection.Remove(replacement),
            () => collection.RemoveAt(0),
            () => collection.Clear(),
            () => collection[0] = replacement,
        ];

        foreach (var mutate in mutations)
        {
            var refusal = await Assert.That(mutate).Throws<NotSupportedException>();

            await Assert.That(refusal!.Message).Contains(childType);
            await Assert.That(refusal.Message).Contains(fieldName);
            await Assert.That(refusal.Message).Contains(ownerType);
            await Assert.That(refusal.Message).Contains(ownerId);
            await Assert
                .That(refusal.Message)
                .Contains("stateless session, which never writes collection changes");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TrackedAddRebindsStatelessFetchedBagAndRemovesBeforeFlushWithoutOrphanDelete(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "from-stateless", 1, null));
        world.ReturnsSlats((10, "s10", 1), (11, "s11", 1));

        Crate crate;
        await using (var stateless = world.Open())
        {
            crate = (
                await stateless.Query<Crate>().Fetch(CrateAssociations.Slats).List(api)
            ).Single();
        }

        var firstSlat = crate.Slats[0];
        var secondSlat = crate.Slats[1];

        using var tracked = world.Factory.OpenSession();

        tracked.Add(crate);

        await Assert.That(LazyCollections.IsInitialized(crate.Slats)).IsTrue();
        await Assert.That(crate.Slats.IsReadOnly).IsFalse();

        // Removing a fetched member before the first flush must not emit a DELETE: Rebound keeps no snapshot.
        crate.Slats.Remove(firstSlat);

        var beforeFirstFlush = world.Texts.Count;

        await tracked.Flush(api);

        var firstFlushTexts = world.Texts.Skip(beforeFirstFlush).ToArray();

        await Assert
            .That(firstFlushTexts)
            .Contains(
                "INSERT INTO \"crates\" (\"id\", \"title\", \"version\", \"depot_id\") VALUES ($1, $2, $3, $4)"
            );
        await Assert
            .That(
                firstFlushTexts.Count(text =>
                    text.StartsWith("INSERT INTO \"slats\"", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(1);
        await Assert
            .That(
                firstFlushTexts.Any(text =>
                    text.StartsWith("DELETE FROM \"slats\"", StringComparison.Ordinal)
                )
            )
            .IsFalse();

        // Removing the surviving fetched member after flush emits the orphan DELETE from the captured snapshot.
        var beforeSecondFlush = world.Texts.Count;

        crate.Slats.Remove(secondSlat);
        await tracked.Flush(api);

        var secondFlushTexts = world.Texts.Skip(beforeSecondFlush).ToArray();

        await Assert.That(secondFlushTexts).Contains("DELETE FROM \"slats\" WHERE \"id\" = $1");
    }

    private sealed class BaseReadOnlyLoader()
        : CollectionLoader<Slat>(
            typeof(Crate),
            "_slats",
            Cascade.None,
            optimisticLock: false,
            readOnly: true
        )
    {
        internal override bool IsLoadedBy(object session) => false;

        internal override void ThrowIfDisconnected(object owner) { }

        internal override List<Slat> Load(object owner) => [];

        internal override ValueTask<List<Slat>> LoadAsync(
            object owner,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<List<Slat>>([]);
    }
}
