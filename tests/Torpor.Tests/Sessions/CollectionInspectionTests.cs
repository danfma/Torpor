using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;
using Torpor.Tests.Sessions.Fakes;
using TUnit.Core;

namespace Torpor.Tests.Sessions;

public sealed class CollectionInspectionTests
{
    [Test]
    public async Task LeavingASourceWithoutOrphanDeletionDoesNotMakeAKeyOwnedMoveClean()
    {
        var sourceOwner = new object();
        var targetOwner = new object();
        var member = new object();
        var trackers = new InspectionMembers();
        var sourceLoader = new InspectionLoader(Cascade.Persist);

        var targetLoader = new InspectionLoader(
            Cascade.All | Cascade.DeleteOrphans,
            new InspectionOwnerKey()
        );

        var source = new PersistentBag<object>(
            sourceOwner,
            sourceLoader,
            [member],
            modified: false
        );

        var target =
            (IList<object>)
                new PersistentBag<object>(targetOwner, targetLoader, [], modified: false);

        trackers.Standings.Add(member, EntityStanding.Loaded);
        trackers.Owners.Add(member, sourceOwner);
        source.Remove(member);
        target.Add(member);

        var inspection = new CollectionWriteInspection(trackers);

        var visit = new CollectionCascade(
            inspection,
            targetOwner,
            CascadeMode.Loaded,
            new InspectionLoaders(targetLoader)
        );

        visit.Visit(0, ref target, 1);

        await Assert.That(inspection.HasWrites).IsTrue();
        await Assert.That(trackers.OwnerOf(member)).IsSameReferenceAs(sourceOwner);
        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.Links).IsEqualTo(0);

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            targetOwner,
            CascadeMode.Loaded,
            new InspectionLoaders(targetLoader)
        );

        await Assert
            .That(() => flush.Visit(0, ref target, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("cannot move");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task BothVisitorsUseTheLoaderIdentityInTheUnreadFieldGate(bool foreign)
    {
        var owner = new object();
        var loader = new InspectionLoader(Cascade.Persist);
        var bagLoader = foreign ? new InspectionLoader(Cascade.Persist) : loader;
        var loaders = new InspectionLoaders(loader);
        var trackers = new InspectionMembers();

        var field =
            (IList<object>)new PersistentBag<object>(owner, bagLoader, null, modified: false);

        var inspection = new CollectionWriteInspection(trackers);
        var visit = new CollectionCascade(inspection, owner, CascadeMode.Loaded, loaders);

        visit.Visit(0, ref field, 1);

        await Assert.That(loaders.HoldsCalls).IsEqualTo(1);
        await Assert.That(inspection.HasWrites).IsFalse();
        await Assert.That(((PersistentBag<object>)field).Loader).IsSameReferenceAs(bagLoader);

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Loaded,
            loaders
        );

        flush.Visit(0, ref field, 1);

        await Assert.That(loaders.HoldsCalls).IsEqualTo(2);
        await Assert.That(((PersistentBag<object>)field).Loader).IsSameReferenceAs(loader);
        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.Links).IsEqualTo(0);
    }

    [Test]
    public async Task ADuplicateNewInstanceIsAdmittedAndLinkedOnce()
    {
        var owner = new object();
        var member = new object();
        var trackers = new InspectionMembers();

        var loader = new InspectionLoader(
            Cascade.All | Cascade.DeleteOrphans,
            new InspectionOwnerKey()
        );

        var field = (IList<object>)new List<object> { member, member };

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Added,
            new InspectionLoaders(loader)
        );

        flush.Visit(0, ref field, 1);

        await Assert.That(trackers.Admissions).IsEqualTo(1);
        await Assert.That(trackers.Links).IsEqualTo(1);
    }

    [Test]
    public async Task ARemovedMemberAfterANewMemberPreventsEveryAdmission()
    {
        var owner = new object();
        var fresh = new object();
        var removed = new object();
        var trackers = new InspectionMembers();
        var loader = new InspectionLoader(Cascade.Persist);
        var field = (IList<object>)new List<object> { fresh, removed };

        var flush = new CollectionCascade(
            new CollectionCascadePass(trackers),
            owner,
            CascadeMode.Added,
            new InspectionLoaders(loader)
        );

        trackers.Standings.Add(removed, EntityStanding.Removed);

        await Assert
            .That(() => flush.Visit(0, ref field, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("that the session deleted");

        await Assert.That(trackers.Admissions).IsEqualTo(0);
        await Assert.That(trackers.StandingOf(fresh)).IsEqualTo(EntityStanding.Untracked);
    }

    [Test]
    public async Task ACompletedVisitorStopsBeforeTheNextTrackedOwner()
    {
        var tracker = Widgets.NewTracker();
        var visitor = new StoppingCollectionVisitor();

        tracker.Add(new Widget("first", "first"));
        tracker.Add(new Widget("second", "second"));
        tracker.CascadeCollections(visitor);

        await Assert.That(visitor.Owners).IsEqualTo(1);
    }
}
