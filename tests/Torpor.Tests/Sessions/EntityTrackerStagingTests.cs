using System;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Entity staging on the tracker (ADR-0006, Decision 9): while a staging set is open, a query row
/// that misses the identity map is hydrated into the set instead of the map. The entity statement
/// publishes the set all-or-nothing when its call succeeds and drops it when the call fails; a
/// staged key is reserved while the set is open.
/// </summary>
public sealed class EntityTrackerStagingTests
{
    [Test]
    public async Task AStagedMissIsTrackedOnlyOncePublished()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();

        var widget = Row(tracker, "a", "first");

        await Assert.That(tracker.TryFind("a", out _)).IsFalse();

        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
        await Assert.That(tracker.HasWrite(0)).IsFalse();
    }

    [Test]
    public async Task APublishedEntityIsDirtyCheckedFromItsStagedSnapshot()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();

        var widget = Row(tracker, "a", "first");

        tracker.PublishStaged();
        widget.Name = "changed";

        await Assert.That(tracker.HasWrite(0)).IsTrue();
    }

    [Test]
    public async Task ADroppedSetTracksNothingAndClosesTheSet()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();
        Row(tracker, "a", "first");
        Row(tracker, "b", "second");
        tracker.DropStaged();

        await Assert.That(tracker.TryFind("a", out _)).IsFalse();
        await Assert.That(tracker.TryFind("b", out _)).IsFalse();

        tracker.OpenStaging();

        var again = Row(tracker, "a", "again");

        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(again);
        await Assert.That(tracker.TryFind("b", out _)).IsFalse();
    }

    [Test]
    public async Task ADuplicateRowGivesTheStagedInstanceWithoutHydratingAndReportsNoNewEntity()
    {
        var tracker = NewTracker();
        var reader = new OneRowReader(["name", "id"], ["first", "a"]);
        var duplicate = new OneRowReader(["name", "id"], [null, "a"]);

        tracker.OpenStaging();

        var first = tracker.Materialize(reader, Map(1, 0), out var addedOnMiss);
        var second = tracker.Materialize(duplicate, Map(1, 0), out var addedOnDuplicate);

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(addedOnMiss).IsTrue();
        await Assert.That(addedOnDuplicate).IsFalse();
    }

    [Test]
    public async Task ATrackedRowIsAHitWhileStagingAndReportsNoNewEntity()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "added");

        tracker.Add(added);
        tracker.OpenStaging();

        var materialized = tracker.Materialize(
            new OneRowReader(["name", "id"], [null, "a"]),
            Map(1, 0),
            out var addedEntity
        );

        tracker.PublishStaged();

        await Assert.That(materialized).IsSameReferenceAs(added);
        await Assert.That(addedEntity).IsFalse();
    }

    [Test]
    public async Task AddOfAStagedKeyThrowsWhileTheSetIsOpenAndWorksOnceItIsDropped()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();
        Row(tracker, "a", "staged");

        await Assert
            .That(() => tracker.Add(new Widget("a", "other")))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("'a'");

        tracker.Add(new Widget("b", "another key"));
        tracker.DropStaged();

        var added = new Widget("a", "after the call");

        tracker.Add(added);

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(added);
    }

    [Test]
    public async Task AddOfAPublishedKeyThrowsAsForAnyTrackedKey()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();
        Row(tracker, "a", "staged");
        tracker.PublishStaged();

        await Assert
            .That(() => tracker.Add(new Widget("a", "other")))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("already tracked");
    }

    [Test]
    public async Task OpeningASecondSetThrowsAndKeepsTheOpenOne()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();

        var widget = Row(tracker, "a", "first");

        await Assert
            .That(tracker.OpenStaging)
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("already open");

        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
    }

    /// <summary>
    /// A nested query of the same entity type, started by a converter while a row hydrates, fails
    /// at its own open; a converter that catches it cannot drop the outer set.
    /// </summary>
    [Test]
    public async Task ANestedOpenFromAConverterThrowsWithoutDroppingTheOuterSet()
    {
        var tracker = NewHookedTracker();
        Exception? nested = null;

        HookedWidgetPersistence.DuringHydrate = _ =>
        {
            try
            {
                tracker.OpenStaging();
            }
            catch (InvalidOperationException exception)
            {
                nested = exception;
            }
        };

        tracker.OpenStaging();

        var first = Row(tracker, "a", "first");
        var second = Row(tracker, "b", "second");

        HookedWidgetPersistence.DuringHydrate = null;
        tracker.PublishStaged();

        await Assert.That(nested).IsNotNull();
        await Assert.That(nested!.Message).Contains("already open");
        await Assert.That(tracker.TryFind("a", out var a)).IsTrue();
        await Assert.That(a).IsSameReferenceAs(first);
        await Assert.That(tracker.TryFind("b", out var b)).IsTrue();
        await Assert.That(b).IsSameReferenceAs(second);
    }

    /// <summary>
    /// A converter that adds the row's own key while it hydrates: the probe after <c>Hydrate</c>
    /// finds it tracked and throws, so the row is never staged and publishing cannot meet it.
    /// </summary>
    [Test]
    public async Task AKeyAddedWhileItsRowHydratesThrowsInsteadOfBeingStaged()
    {
        var tracker = NewHookedTracker();
        var added = new Widget("a", "added by a converter");

        HookedWidgetPersistence.DuringHydrate = id => tracker.Add(added);
        tracker.OpenStaging();

        await Assert
            .That(() => Row(tracker, "a", "row"))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("already tracked");

        HookedWidgetPersistence.DuringHydrate = null;
        tracker.PublishStaged();

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(added);
    }

    /// <summary>
    /// Publishing validates every staged key before it adds any. Here the get-by-id path, which does
    /// not see the set, tracked one staged key first: nothing is published and the set is closed.
    /// </summary>
    [Test]
    public async Task PublishingIsAllOrNothingAndClosesTheSetWhenItFails()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();
        Row(tracker, "a", "first");
        Row(tracker, "b", "second");

        var loaded = tracker.Load(new OneRowReader(["id", "name"], ["b", "loaded"]), "b");

        await Assert
            .That(tracker.PublishStaged)
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("'b'");

        await Assert.That(tracker.TryFind("a", out _)).IsFalse();
        await Assert.That(tracker.TryFind("b", out var b)).IsTrue();
        await Assert.That(b).IsSameReferenceAs(loaded);

        tracker.OpenStaging();
        tracker.DropStaged();
        tracker.Add(new Widget("a", "no reservation left"));
    }

    [Test]
    public async Task WithoutAnOpenSetRowsJoinTheIdentityMapAsRead()
    {
        var tracker = NewTracker();

        var widget = Row(tracker, "a", "first");

        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
    }
}
