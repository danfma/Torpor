using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The query path of the tracker (ADR-0006, Decision 8): a row read through a resolved column map
/// reads its key, probes the identity map, and only on a miss hydrates and tracks the entity.
/// </summary>
public sealed class EntityTrackerMaterializeTests
{
    [Test]
    public async Task AMissHydratesTheRowThroughTheColumnMapAndTracksItAsLoaded()
    {
        var tracker = NewTracker();
        var reader = new OneRowReader(["name", "id"], ["first", "a"]);

        var widget = tracker.Materialize(reader, Map(1, 0));

        await Assert.That(widget.Id).IsEqualTo("a");
        await Assert.That(widget.Name).IsEqualTo("first");
        await Assert.That(tracker.TryFind("a", out var tracked)).IsTrue();
        await Assert.That(tracked).IsSameReferenceAs(widget);
        await Assert.That(tracker.HasWrite(0)).IsFalse();
    }

    [Test]
    public async Task AMaterializedEntityIsDirtyCheckedAfterwards()
    {
        var tracker = NewTracker();
        var widget = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "first"]),
            Map(0, 1)
        );

        widget.Name = "changed";

        await Assert.That(tracker.HasWrite(0)).IsTrue();
    }

    [Test]
    public async Task ATrackedRowReturnsTheTrackedInstanceAndOverwritesNothing()
    {
        var tracker = NewTracker();
        var first = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "first"]),
            Map(0, 1)
        );

        first.Name = "changed in memory";

        var second = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "second"]),
            Map(0, 1)
        );

        await Assert.That(second).IsSameReferenceAs(first);
        await Assert.That(second.Name).IsEqualTo("changed in memory");
    }

    [Test]
    public async Task ARowOfAnAddedEntityReturnsTheAddedInstance()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "added");

        tracker.Add(added);

        var materialized = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "from the row"]),
            Map(0, 1)
        );

        await Assert.That(materialized).IsSameReferenceAs(added);
        await Assert.That(materialized.Name).IsEqualTo("added");
    }

    [Test]
    public async Task ARowOfAnEntityBeingInsertedReturnsThatInstanceAsGetDoes()
    {
        var tracker = NewTracker();
        var added = new Widget("a", "added");

        tracker.Add(added);
        tracker.NextWrite(0);

        var materialized = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "from the row"]),
            Map(0, 1)
        );

        await Assert.That(tracker.TryFind("a", out var found)).IsTrue();
        await Assert.That(materialized).IsSameReferenceAs(found);
        await Assert.That(materialized).IsSameReferenceAs(added);
    }

    [Test]
    public async Task ARowOfAnEntityBeingUpdatedReturnsThatInstanceAndKeepsItsChanges()
    {
        var tracker = NewTracker();
        var loaded = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "first"]),
            Map(0, 1)
        );

        loaded.Name = "changed";
        tracker.NextWrite(0);

        var materialized = tracker.Materialize(
            new OneRowReader(["id", "name"], ["a", "first"]),
            Map(0, 1)
        );

        await Assert.That(materialized).IsSameReferenceAs(loaded);
        await Assert.That(materialized.Name).IsEqualTo("changed");
    }

    [Test]
    public async Task ANullKeyIsATorporErrorNamingTheEntityAndThePersistence()
    {
        var tracker = NewTracker();
        var reader = new OneRowReader(["id", "name"], [null, "first"]);

        await Assert
            .That(() => tracker.Materialize(reader, Map(0, 1)))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("read as null")
            .And.HasMessageContaining(nameof(Widget))
            .And.HasMessageContaining(nameof(WidgetPersistence));
    }

    private static EntityTracker<Widget, string> NewTracker() =>
        new EntityTracker<Widget, string, WidgetSnapshot, WidgetPersistence>(
            new EntityStatements(
                WidgetPersistence.Shape,
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional
            )
        );

    private static ColumnMap Map(params int[] readerOrdinals) => NewColumnMap(readerOrdinals);

    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ColumnMap NewColumnMap(int[] readerOrdinals);

    private sealed class Widget(string id, string name)
    {
        public string Id { get; } = id;

        public string Name { get; set; } = name;
    }

    private readonly record struct WidgetSnapshot(string Name);

    /// <summary>A hand-written persistence that reads every column through the map; a NULL key reads as null.</summary>
    private sealed class WidgetPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static EntityShape Shape { get; } =
            EntityShape.Create("widgets", ["id", "name"], ["id"]);

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap =>
            reader.IsDBNull(columns[0]) ? null! : reader.GetString(columns[0]);

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap => new(id, reader.GetString(columns[1]));

        public static WidgetSnapshot Capture(Widget entity) => new(entity.Name);

        public static string IdOf(Widget entity) => entity.Id;

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) =>
            entity.Name == snapshot.Name ? default : default(ColumnSet).With(1);

        public static void BindId(string id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(Widget entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }
}
