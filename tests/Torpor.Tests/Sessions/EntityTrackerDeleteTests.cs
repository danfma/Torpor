using System;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions;

/// <summary>
/// How the tracker answers <c>Get</c> and a get-by-id row for an entity marked for deletion
/// (ADR-0007, Decision 2): the table stores entries; the tracker decides what a removed one means.
/// </summary>
public sealed class EntityTrackerDeleteTests
{
    [Test]
    public async Task TryFindReportsARemovedEntryAsFoundWithoutItsEntity()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        tracker.Delete(widget);

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var found)).IsTrue();
        await Assert.That(found).IsNull();
    }

    [Test]
    public async Task TryFindReportsAnEntryBeingDeletedAsFoundWithoutItsEntity()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        tracker.Delete(widget);

        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var found)).IsTrue();
        await Assert.That(found).IsNull();
    }

    [Test]
    public async Task LoadReturnsNullWhenTheRowsOwnKeyIsTrackedAsRemoved()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        tracker.Delete(widget);

        // A non-binary collation matched the requested "A" to the row "a".
        var loaded = tracker.Load(
            new OneRowReader(["id", "name"], ["a", null]),
            "A",
            ReadMode.NoPromotion
        );

        await Assert.That(loaded).IsNull();
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsTrue();
    }

    [Test]
    public async Task LoadReturnsTheTrackedInstanceWhenTheRowsOwnKeyIsNotRemoved()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        var loaded = tracker.Load(
            new OneRowReader(["id", "name"], ["a", null]),
            "A",
            ReadMode.NoPromotion
        );

        await Assert.That(loaded).IsSameReferenceAs(widget);
    }

    [Test]
    public async Task AddOfAnEntryBeingDeletedThrows()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        tracker.Delete(widget);
        tracker.NextWrite(WriteKind.Delete, 0);

        await Assert
            .That(() => tracker.Add(widget))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is being written by a flush");
    }

    [Test]
    public async Task DeleteOfAnEntryBeingWrittenThrows()
    {
        var tracker = NewTracker();
        var inserting = new Widget("n", "new");
        var updating = Row(tracker, "u", "loaded");
        var deleting = Row(tracker, "d", "loaded");

        tracker.Add(inserting);
        updating.Name = "changed";
        tracker.Delete(deleting);

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.Update, 0).Exists).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();

        await Assert
            .That(() => tracker.Delete(inserting))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is being written by a flush");

        await Assert
            .That(() => tracker.Delete(updating))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is being written by a flush");

        await Assert
            .That(() => tracker.Delete(deleting))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is being written by a flush");
    }

    [Test]
    public async Task AddOfADeletedInstanceTheTrackerNeverSawInsertsIt()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.Add(widget);

        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AddOfAFailedDeleteOfAnInstanceTheTrackerNeverSawStillInsertsIt()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.NextWrite(WriteKind.Delete, 0);
        tracker.RejectWrites();
        tracker.Add(widget);

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
    }

    [Test]
    public async Task DeleteOfAnInstanceAddedAfterAnUnseenDeleteGoesBackToRemovedNotForgotten()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.Add(widget);
        tracker.Delete(widget);

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AddAfterTheSecondDeleteOfAnUnseenInstanceInsertsItAgain()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.Add(widget);
        tracker.Delete(widget);
        tracker.Add(widget);

        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AnUnseenInstanceThatWasInsertedGoesBackToLoadedNotNew()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.Add(widget);
        tracker.NextWrite(WriteKind.Insert, 0);
        tracker.AcceptWrites();

        // Now loaded: a delete and an add of it go back to loaded, not to new.
        tracker.Delete(widget);
        tracker.Add(widget);

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsFalse();
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var found)).IsTrue();
        await Assert.That(found).IsSameReferenceAs(widget);
    }

    [Test]
    public async Task ATrackerKeepsTheFlushRankItWasCreatedWith()
    {
        var ranked = new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            WidgetPersistence,
            NoOwnership<Widget>
        >(Statements(WidgetPersistence.Shape), flushRank: 3, AssociationLoaders.None, default);

        await Assert.That(ranked.FlushRank).IsEqualTo(3);
        await Assert.That(NewTracker().FlushRank).IsEqualTo(0);
    }
}
