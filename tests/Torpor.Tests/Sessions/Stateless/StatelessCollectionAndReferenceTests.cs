using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.ReadOnly;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Collections and references on entities read through a stateless session (ADR-0033, Decision 5):
/// collections carry detached uninitialized bags that refuse loading with Decision 9's message and
/// can rebind into a tracked session; many-to-one references hold unloaded keys and may be
/// fetched per association without session caching.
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

        var fromCount = await Assert
            .That(() => crate.Slats.Count)
            .Throws<LazyInitializationException>();
        await Assert.That(() => crate.Slats.GetEnumerator()).Throws<LazyInitializationException>();
        await Assert
            .That(() => crate.Slats.Add(new Slat(1, "s")))
            .Throws<LazyInitializationException>();
        await Assert
            .That(() => ((IPersistentCollection)crate.Slats).Initialize())
            .Throws<LazyInitializationException>();
        await Assert
            .That(async () => await ((IPersistentCollection)crate.Slats).InitializeAsync(default))
            .Throws<LazyInitializationException>();

        await Assert
            .That(fromCount!.Message)
            .Contains("stateless session, which never loads collections");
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
    public async Task FetchRefusesCollectionDescriptorsImmediatelyAtFetchBeforeSendingAnySql()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        var query = session.Query<Crate>();

        var failure = await Assert
            .That(() => query.Fetch(CrateAssociations.Slats))
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("does not fetch collections");
        await Assert.That(failure.Message).Contains("Crate.Slats");
        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    public async Task FetchValidatesForgedDescriptorsWithArgumentExceptionBeforeCollectionRefusal()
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
}
