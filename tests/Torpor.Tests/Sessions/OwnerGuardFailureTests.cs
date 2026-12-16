using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// After a failure nothing stays flagged (ADR-0024, Decision 3): the pass marks guards only after every
/// verification that can throw, and a rejected flush forgets the guards it never wrote too, so the
/// next flush's pass recomputes them from the collections, which are still modified.
/// </summary>
public sealed class OwnerGuardFailureTests
{
    [Test]
    public async Task AnUnownedChildMakesTheRunThrowBeforeAnyGuardIsMadeDue()
    {
        var trackers = new InspectionMembers
        {
            VerificationFailure = new InvalidOperationException("unowned child"),
        };

        var pass = PassWithAModifiedCollection(trackers, out _);

        await Assert.That(() => pass.Run()).Throws<InvalidOperationException>();
        await Assert.That(trackers.DueOwners).IsEmpty();
        await Assert.That(pass.HasDueOwners).IsFalse();
    }

    [Test]
    public async Task AnUnownedChildMakesTheAsyncRunThrowBeforeAnyGuardIsMadeDue()
    {
        var trackers = new InspectionMembers
        {
            VerificationFailure = new InvalidOperationException("unowned child"),
        };

        var pass = PassWithAModifiedCollection(trackers, out _);

        await Assert
            .That(async () => await pass.RunAsync(default))
            .Throws<InvalidOperationException>();

        await Assert.That(trackers.DueOwners).IsEmpty();
    }

    [Test]
    public async Task AVerifiedRunMakesTheOwnerDueOnce()
    {
        var trackers = new InspectionMembers();
        var pass = PassWithAModifiedCollection(trackers, out var owner);

        pass.Run();

        await Assert.That(trackers.DueOwners.Count).IsEqualTo(1);
        await Assert.That(ReferenceEquals(trackers.DueOwners[0], owner)).IsTrue();
        await Assert.That(pass.HasDueOwners).IsTrue();
    }

    [Test]
    public async Task ARejectedFlushForgetsAGuardThatWasDueButNeverFound()
    {
        var (tracker, ledger) = EntityTrackerVersionGuardTests.Counter();

        await Assert.That(tracker.MarkVersionDue(ledger)).IsTrue();

        tracker.RejectWrites();

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
    }

    [Test]
    public async Task ARejectedFlushForgetsTheLaterGuardsOfAStaleFirstOneAndTheNextPassRecomputesThem()
    {
        var (tracker, first) = EntityTrackerVersionGuardTests.Counter();
        var second = Widgets.Row(tracker, "b", "second");

        await Assert.That(tracker.MarkVersionDue(first)).IsTrue();
        await Assert.That(tracker.MarkVersionDue(second)).IsTrue();

        // The first guard is found and written; the cursor never reaches the second.
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.RejectWrites();

        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();

        // The next flush's pass makes both due again and the counts balance.
        await Assert.That(tracker.MarkVersionDue(first)).IsTrue();
        await Assert.That(tracker.MarkVersionDue(second)).IsTrue();
        tracker.NextWrite(WriteKind.VersionOnly, 0);
        tracker.NextWrite(WriteKind.VersionOnly, 1);
        tracker.AcceptWrites();

        await Assert.That(first.Version).IsEqualTo(1);
        await Assert.That(second.Version).IsEqualTo(1);
        await Assert.That(tracker.HasWrite(WriteKind.VersionOnly, 0)).IsFalse();
    }

    private static CollectionCascadePass PassWithAModifiedCollection(
        InspectionMembers trackers,
        out object owner
    )
    {
        var theOwner = new object();
        var loader = new InspectionLoader(Cascade.None);
        var pass = new CollectionCascadePass(trackers);

        trackers.OnWritePass = writePass =>
        {
            IList<object> field = new PersistentBag<object>(theOwner, loader, [], modified: true);

            new CollectionCascade(
                writePass,
                theOwner,
                CascadeMode.Loaded,
                new InspectionLoaders(loader)
            ).Visit(0, ref field, 1);
        };

        owner = theOwner;

        return pass;
    }
}
