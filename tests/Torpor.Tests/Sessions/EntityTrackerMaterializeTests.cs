using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The query path of the tracker (ADR-0006, Decision 8), reached as <c>AddEntity&lt;TEntity&gt;()</c>
/// reaches it, through <see cref="EntityTracker{TEntity}"/>: a row read through a resolved column
/// map reads its key, probes the identity map, and only on a miss hydrates and tracks the entity.
/// A row with a NULL name cannot be hydrated, so it proves that a hit hydrates nothing.
/// </summary>
public sealed class EntityTrackerMaterializeTests
{
    [Test]
    public async Task AMissHydratesTheRowThroughTheColumnMapAndTracksItAsLoaded()
    {
        var tracker = NewTracker();

        var widget = Row(tracker, "a", "first");

        await Assert.That(widget.Id).IsEqualTo("a");
        await Assert.That(widget.Name).IsEqualTo("first");
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsFalse();
    }

    [Test]
    public async Task ReportsWhetherTheRowAddedANewEntity()
    {
        var tracker = NewTracker();
        var reader = new OneRowReader(["name", "id"], ["first", "a"]);

        tracker.Materialize(
            reader,
            Map(1, 0),
            EntityRefresh.None,
            ReadMode.NoPromotion,
            out var addedOnMiss
        );
        tracker.Materialize(
            reader,
            Map(1, 0),
            EntityRefresh.None,
            ReadMode.NoPromotion,
            out var addedOnHit
        );

        await Assert.That(addedOnMiss).IsTrue();
        await Assert.That(addedOnHit).IsFalse();
    }

    [Test]
    public async Task AMaterializedEntityIsDirtyCheckedAfterwards()
    {
        var tracker = NewTracker();
        var widget = Row(tracker, "a", "first");

        widget.Name = "changed";

        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsTrue();
    }

    [Test]
    public async Task ATrackedRowReturnsTheTrackedInstanceWithoutHydrating()
    {
        var tracker = NewTracker();
        var first = Row(tracker, "a", "first");

        var second = Row(tracker, "a", null);

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(second.Name).IsEqualTo("first");
    }

    [Test]
    public async Task AHitKeepsTheInMemoryChangesAndTheirSnapshot()
    {
        var tracker = NewTracker();
        var first = Row(tracker, "a", "first");

        first.Name = "changed in memory";

        var second = Row(tracker, "a", "second");

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(second.Name).IsEqualTo("changed in memory");
        await Assert.That(tracker.HasWrite(WriteKind.Update, 0)).IsTrue();
    }

    [Test]
    public async Task ARowOfAnAddedEntityReturnsTheAddedInstanceStillToInsert()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "added");

        tracker.Add(added);

        var materialized = Row(tracker, "a", null);

        await Assert.That(materialized).IsSameReferenceAs(added);
        await Assert.That(materialized.Name).IsEqualTo("added");
        await Assert.That(tracker.NextWrite(WriteKind.Insert, 0).Kind).IsEqualTo(WriteKind.Insert);
    }

    [Test]
    public async Task ARowOfAnEntityBeingInsertedReturnsThatInstanceAsGetDoes()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "added");

        tracker.Add(added);
        tracker.NextWrite(WriteKind.Insert, 0);

        var materialized = Row(tracker, "a", null);

        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var found)).IsTrue();
        await Assert.That(materialized).IsSameReferenceAs(found);
        await Assert.That(materialized).IsSameReferenceAs(added);
    }

    [Test]
    public async Task ARowOfARemovedEntityReturnsThatInstanceWhileGetDoesNot()
    {
        var tracker = NewTracker();
        var loaded = Row(tracker, "a", "first");

        tracker.Delete(loaded);

        var materialized = Row(tracker, "a", null);

        await Assert.That(materialized).IsSameReferenceAs(loaded);
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var found)).IsTrue();
        await Assert.That(found).IsNull();
    }

    [Test]
    public async Task ARowOfAnEntityBeingUpdatedReturnsThatInstanceAndKeepsItsChanges()
    {
        var tracker = NewTracker();
        var loaded = Row(tracker, "a", "first");

        loaded.Name = "changed";
        tracker.NextWrite(WriteKind.Update, 0);

        var materialized = Row(tracker, "a", null);

        await Assert.That(materialized).IsSameReferenceAs(loaded);
        await Assert.That(materialized.Name).IsEqualTo("changed");
    }

    [Test]
    public async Task AFailedHydrationLeavesTheKeyUntrackedAndALaterRowMaterializes()
    {
        var tracker = NewTracker();

        await Assert.That(() => Row(tracker, "a", null)).ThrowsExactly<InvalidCastException>();
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out _)).IsFalse();

        var widget = Row(tracker, "a", "valid");

        await Assert.That(widget.Name).IsEqualTo("valid");
        await Assert.That(tracker.TryFind("a", ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
    }

    [Test]
    public async Task MaterializeAndLoadShareOneIdentityMap()
    {
        var tracker = NewTracker();
        var queried = Row(tracker, "a", "queried");
        var loaded = tracker.Load(
            new OneRowReader(["id", "name"], ["b", "loaded"]),
            "b",
            ReadMode.NoPromotion
        );

        await Assert.That(Row(tracker, "b", null)).IsSameReferenceAs(loaded);
        await Assert
            .That(
                tracker.Load(
                    new OneRowReader(["id", "name"], ["a", null]),
                    "A",
                    ReadMode.NoPromotion
                )
            )
            .IsSameReferenceAs(queried);
    }

    [Test]
    public async Task AValueTypeKeyIsProbedAndTrackedLikeAReferenceKey()
    {
        var tracker = NewGadgetTracker();
        var first = Row(tracker, "7", "first");

        var second = Row(tracker, "7", null);

        await Assert.That(first.Id).IsEqualTo(7);
        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(tracker.TryFind(7, ReadMode.NoPromotion, out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(first);
    }

    [Test]
    public async Task ANullKeyIsATorporErrorNamingTheEntityAndThePersistence()
    {
        var tracker = NewTracker();

        await Assert
            .That(() => Row(tracker, null, "first"))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("read as null")
            .And.HasMessageContaining(nameof(Widget))
            .And.HasMessageContaining(nameof(WidgetPersistence));
    }

    [Test]
    public async Task TheCompiledEntityResolvesQueryColumnsAgainstItsModelsShape()
    {
        var model = new EntityModel<Widget, string, WidgetSnapshot, WidgetPersistence>();
        var compiled = new CompiledEntity(model, null!, flushRank: 0);

        var columns = compiled.ColumnMaps.For(
            "SELECT name, id FROM widgets",
            OneRowReader.WithHeader("name", "id")
        );

        await Assert.That(columns[0]).IsEqualTo(1);
        await Assert.That(columns[1]).IsEqualTo(0);
        await Assert.That(compiled.ColumnMaps).IsSameReferenceAs(compiled.ColumnMaps);
        await Assert
            .That(() =>
                compiled.ColumnMaps.For("SELECT name FROM widgets", OneRowReader.WithHeader("name"))
            )
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(model.EntityName);
    }
}
