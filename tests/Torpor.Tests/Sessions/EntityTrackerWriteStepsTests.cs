using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The insert and delete steps of a flush skip a tracker with no new or removed entry (benchmark
/// note 0013), so after every state change the tracker must still find each pending write: a count
/// that missed a transition would skip a write here.
/// </summary>
public sealed class EntityTrackerWriteStepsTests
{
    [Test]
    public async Task ALoadedEntityAloneHasNoInsertAndNoDelete()
    {
        var tracker = NewTracker();

        _ = Row(tracker, "a", "first");

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsFalse();
    }

    [Test]
    public async Task AnAddAfterTakingBackAnotherIsStillInserted()
    {
        var tracker = NewTracker();
        var first = new Widget("a", "first");

        tracker.Add(first);
        tracker.Delete(first);

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();

        tracker.Add(new Widget("b", "second"));

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
    }

    [Test]
    public async Task ADeleteAfterCancellingAnotherIsStillDeleted()
    {
        var tracker = NewTracker();
        var first = Row(tracker, "a", "first");
        var second = Row(tracker, "b", "second");

        tracker.Delete(first);
        tracker.Add(first);

        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsFalse();

        tracker.Delete(second);

        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
    }

    [Test]
    public async Task ARejectedInsertAndDeleteArePendingAgain()
    {
        var tracker = NewTracker();

        tracker.Add(new Widget("a", "first"));
        tracker.Delete(Row(tracker, "b", "second"));

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsFalse();

        tracker.RejectWrites();

        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AnAcceptedFlushLeavesNothingPendingAndLaterWritesAreFound()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "first");

        tracker.Add(added);
        tracker.Delete(Row(tracker, "b", "second"));
        tracker.NextWrite(WriteKind.Insert, 0);
        tracker.NextWrite(WriteKind.Delete, 0);
        tracker.AcceptWrites();

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsFalse();

        tracker.Delete(added);
        tracker.Add(new Widget("c", "third"));

        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Exists).IsTrue();
    }

    [Test]
    public async Task AnUnseenDeleteCancelledByAnAddIsInsertedAndTakenBackIsDeleted()
    {
        var tracker = NewTracker();
        var widget = new Widget("a", "first");

        tracker.Delete(widget);
        tracker.Add(widget);

        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsTrue();

        tracker.Delete(widget);

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.HasWrite(WriteKind.Delete, 0)).IsTrue();
    }

    [Test]
    public async Task APublishedStagedRowIsDeletedLikeALoadedOne()
    {
        var tracker = NewTracker();

        tracker.OpenStaging();

        var widget = StagedRow(tracker, "a", "first");

        tracker.PublishStaged();
        tracker.Delete(widget);

        await Assert.That(tracker.HasWrite(WriteKind.Insert, 0)).IsFalse();
        await Assert.That(tracker.NextWrite(WriteKind.Delete, 0).Exists).IsTrue();
    }
}
