using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The row source of a locked read (ADR-0020, Decision 5) on its own: what it tracks, what it
/// records while it reads, and what it throws once its reading ended. The widgets' name stands in
/// for their version (<see cref="RevisedWidgetPersistence"/>).
/// </summary>
public sealed class VersionCheckedRowsTests
{
    [Test]
    public async Task ARowNoEntryTracksIsHydratedAndTracked()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);

        var widget = rows.Read(Row("A", "first"));

        rows.End();

        await Assert.That(widget.Name).IsEqualTo("first");
        await Assert.That(tracker.TryFind("A", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
    }

    [Test]
    public async Task ARowThatAgreesWithItsTrackedEntityGivesTheEntityAndEndsQuietly()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);
        var tracked = rows.Read(Row("A", "first"));

        var again = rows.Read(Row("A", "first"));

        rows.End();

        await Assert.That(again).IsSameReferenceAs(tracked);
    }

    [Test]
    public async Task ARowThatDisagreesGivesTheTrackedEntityUnchangedAndIsThrownOnlyAtTheEnd()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);
        var tracked = rows.Read(Row("A", "first"));

        var again = rows.Read(Row("A", "changed elsewhere"));
        var after = rows.Read(Row("B", "second"));

        await Assert.That(again).IsSameReferenceAs(tracked);
        await Assert.That(tracked.Name).IsEqualTo("first");
        await Assert.That(after.Id).IsEqualTo("B");

        var stale = await Assert.That(() => rows.End()).Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(Widget));
        await Assert.That(stale.Identifier).IsEqualTo("A");
    }

    [Test]
    public async Task TheFirstOfSeveralMismatchesIsTheOneThrown()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);

        rows.Read(Row("A", "first"));
        rows.Read(Row("B", "second"));
        rows.Read(Row("B", "changed elsewhere"));
        rows.Read(Row("A", "changed elsewhere"));

        var stale = await Assert.That(() => rows.End()).Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo("B");
    }

    /// <summary>An entry that is new has no row of its own, and one marked for deletion is answered as an unlocked read answers it.</summary>
    [Test]
    public async Task ARowOfANewOrARemovedEntryIsNotCompared()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);
        var added = new Widget("A", "added");
        var removed = rows.Read(Row("B", "second"));

        tracker.Add(added);
        tracker.Delete(removed);

        var asNew = rows.Read(Row("A", "in the database already"));
        var asRemoved = rows.Read(Row("B", "changed elsewhere"));

        rows.End();

        await Assert.That(asNew).IsSameReferenceAs(added);
        await Assert.That(asRemoved).IsSameReferenceAs(removed);
    }

    [Test]
    public async Task ARowOfAnUnversionedEntityAlwaysAgrees()
    {
        var tracker = Widgets.NewTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);
        var tracked = rows.Read(Row("A", "first"));

        var again = rows.Read(Row("A", "changed elsewhere"));

        rows.End();

        await Assert.That(again).IsSameReferenceAs(tracked);
    }

    /// <summary>A lock is read inside the user's transaction, where nothing is staged.</summary>
    [Test]
    public async Task ItRefusesToStage()
    {
        var rows = new VersionCheckedRows<Widget>(Widgets.NewRevisedTracker(), default);

        rows.Stage(false);

        await Assert
            .That(() => rows.Stage(true))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("never staged");
    }

    [Test]
    public async Task ItNamesTheTrackersStaging()
    {
        var tracker = Widgets.NewRevisedTracker();
        var rows = new VersionCheckedRows<Widget>(tracker, default);

        await Assert.That(rows.Staging).IsSameReferenceAs(tracker);
    }

    /// <summary>The list and the unique materializers end their row source when they hand out their result.</summary>
    [Test]
    public async Task TheListAndTheUniqueMaterializersThrowTheMismatchFromTheirResult()
    {
        var tracker = Widgets.NewRevisedTracker();
        var list = new EntityList<Widget, VersionCheckedRows<Widget>>(new(tracker, default));
        var unique = new UniqueEntity<Widget, VersionCheckedRows<Widget>>(new(tracker, default));

        list.Take(Row("A", "first"));
        list.Take(Row("A", "changed elsewhere"));
        unique.Take(Row("A", "changed elsewhere"));

        await Assert.That(() => list.Result).Throws<StaleObjectStateException>();
        await Assert.That(() => unique.Result).Throws<StaleObjectStateException>();
    }

    [Test]
    public async Task TheTrackerTellsTheEntryOfAStaleRowAndNothingOtherwise()
    {
        var tracker = Widgets.NewRevisedTracker();

        tracker.MaterializeLocked(
            Row("A", "first"),
            default(Torpor.Sql.OrderedColumns),
            default,
            out var miss
        );

        tracker.MaterializeLocked(
            Row("A", "first"),
            default(Torpor.Sql.OrderedColumns),
            default,
            out var same
        );

        tracker.MaterializeLocked(
            Row("A", "other"),
            default(Torpor.Sql.OrderedColumns),
            default,
            out var stale
        );

        await Assert.That(miss).IsNull();
        await Assert.That(same).IsNull();
        await Assert.That(stale).IsEqualTo(0);
        await Assert.That(tracker.StaleAt(stale!.Value).Identifier).IsEqualTo("A");
    }

    private static OneRowReader Row(string id, string name) => new(["id", "name"], [id, name]);
}
