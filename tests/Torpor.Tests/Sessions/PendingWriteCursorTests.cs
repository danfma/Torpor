using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The order of a flush (ADR-0007, Decision 4): every insert, then every update, then every delete,
/// across all the trackers; deletes walk the trackers backwards so a parent is deleted after its
/// children.
/// </summary>
public sealed class PendingWriteCursorTests
{
    [Test]
    public async Task WalksInsertsThenUpdatesThenDeletesAcrossTheTrackers()
    {
        var parents = new ScriptedTracker(
            "parents",
            WriteKind.Delete,
            WriteKind.Insert,
            WriteKind.Update
        );

        var children = new ScriptedTracker(
            "children",
            WriteKind.Update,
            WriteKind.Delete,
            WriteKind.Insert
        );

        var walked = Walk(Order(parents, children));

        await Assert
            .That(string.Join(", ", walked))
            .IsEqualTo(
                "Insert parents:1, Insert children:2, Update parents:2, Update children:0, "
                    + "Delete children:1, Delete parents:0"
            );
    }

    [Test]
    public async Task WalksTheGuardsFirstAcrossTheTrackersThenInsertsUpdatesAndDeletes()
    {
        var parents = new ScriptedTracker(
            "parents",
            WriteKind.VersionOnly,
            WriteKind.Insert,
            WriteKind.Update,
            WriteKind.Delete
        );

        var children = new ScriptedTracker(
            "children",
            WriteKind.Update,
            WriteKind.Insert,
            WriteKind.Delete,
            WriteKind.VersionOnly
        );

        var walked = Walk(Order(parents, children));

        await Assert
            .That(string.Join(", ", walked))
            .IsEqualTo(
                "VersionOnly parents:0, VersionOnly children:3, Insert parents:1, Insert children:1, "
                    + "Update parents:2, Update children:0, Delete children:2, Delete parents:3"
            );
    }

    [Test]
    public async Task AFlushThatFoundNoGuardDueSkipsTheGuardPhase()
    {
        var owner = new ScriptedTracker(
            "owner",
            WriteKind.VersionOnly,
            WriteKind.Insert,
            WriteKind.Update
        );

        var cursor = PendingWriteCursor.WithoutGuards(Order(owner));
        var walked = new List<string>();

        for (var write = cursor.Next(); write.Exists; write = cursor.Next())
        {
            walked.Add($"{write.Kind}:{write.Index}");
        }

        await Assert.That(string.Join(", ", walked)).IsEqualTo("Insert:1, Update:2");
    }

    [Test]
    public async Task TheStepAfterTheGuardsIsTheOneAfterTheGuardKindAndBeforeTheInserts()
    {
        await Assert.That(FlushOrder.KindAt(0)).IsEqualTo(WriteKind.VersionOnly);

        await Assert
            .That(FlushOrder.KindAt(FlushOrder.StepAfterGuards - 1))
            .IsEqualTo(WriteKind.VersionOnly);

        await Assert
            .That(FlushOrder.KindAt(FlushOrder.StepAfterGuards))
            .IsEqualTo(WriteKind.Insert);
    }

    [Test]
    public async Task ALookaheadSeesAGuardAsACheckedWrite()
    {
        var cursor = new PendingWriteCursor(
            Order(new ScriptedTracker("owner", WriteKind.VersionOnly, WriteKind.Insert))
        );

        _ = cursor.Next();

        await Assert.That(cursor.HasNext()).IsTrue();
        await Assert.That(cursor.HasCheckedWrite()).IsFalse();

        var guarded = new PendingWriteCursor(
            Order(new ScriptedTracker("owner", WriteKind.Insert, WriteKind.VersionOnly))
        );

        await Assert.That(guarded.HasCheckedWrite()).IsTrue();
    }

    [Test]
    public async Task TellsWhetherAWriteIsLeftWithoutMarkingIt()
    {
        var parents = new ScriptedTracker("parents", WriteKind.Insert);
        var children = new ScriptedTracker("children", WriteKind.Delete);
        var cursor = new PendingWriteCursor(Order(parents, children));

        await Assert.That(cursor.HasNext()).IsTrue();

        var first = cursor.Next();

        await Assert.That(first.Kind).IsEqualTo(WriteKind.Insert);
        await Assert.That(cursor.HasNext()).IsTrue();
        await Assert.That(cursor.HasNext()).IsTrue();

        var second = cursor.Next();

        await Assert.That(second.Kind).IsEqualTo(WriteKind.Delete);
        await Assert.That(ReferenceEquals(second.Source, children)).IsTrue();
        await Assert.That(cursor.HasNext()).IsFalse();
        await Assert.That(cursor.Next().Exists).IsFalse();
    }

    [Test]
    public async Task AWriteKeepsItsTrackerWhenAnotherIsPlacedBeforeItWhileTheFlushRuns()
    {
        var later = new ScriptedTracker("later", rank: 1, WriteKind.Insert);
        var order = Order(later);
        var cursor = new PendingWriteCursor(order);

        var write = cursor.Next();

        // A converter reached by HasNext places a tracker of a lower rank in front of the first.
        var earlier = new ScriptedTracker("earlier", rank: 0, WriteKind.Insert);

        order.Place(earlier);
        _ = cursor.HasNext();

        await Assert.That(ReferenceEquals(write.Source, later)).IsTrue();
    }

    [Test]
    public async Task PlacesTrackersByRankKeepingCreationOrderWithinARank()
    {
        var child = new ScriptedTracker("child", rank: 1, WriteKind.Insert, WriteKind.Delete);
        var firstParent = new ScriptedTracker(
            "firstParent",
            rank: 0,
            WriteKind.Insert,
            WriteKind.Delete
        );
        var secondParent = new ScriptedTracker(
            "secondParent",
            rank: 0,
            WriteKind.Insert,
            WriteKind.Delete
        );

        // Parents first (in creation order) to insert; the child first to delete.
        await Assert
            .That(string.Join(", ", Walk(Order(child, firstParent, secondParent))))
            .IsEqualTo(
                "Insert firstParent:0, Insert secondParent:0, Insert child:0, "
                    + "Delete child:1, Delete secondParent:1, Delete firstParent:1"
            );
    }

    [Test]
    public async Task FindsNothingInTrackersWithNoWrite()
    {
        var cursor = new PendingWriteCursor(Order(new ScriptedTracker("idle")));

        await Assert.That(cursor.HasNext()).IsFalse();
        await Assert.That(cursor.Next().Exists).IsFalse();
    }

    private static FlushOrder Order(params EntityTracker[] trackers)
    {
        var order = new FlushOrder();

        foreach (var tracker in trackers)
        {
            order.Place(tracker);
        }

        return order;
    }

    private static List<string> Walk(FlushOrder order)
    {
        var cursor = new PendingWriteCursor(order);
        var walked = new List<string>();
        var write = cursor.Next();

        while (write.Exists)
        {
            walked.Add($"{write.Kind} {((ScriptedTracker)write.Source).Name}:{write.Index}");
            write = cursor.Next();
        }

        return walked;
    }

    /// <summary>A tracker whose entry <c>i</c> needs the write <c>kinds[i]</c>.</summary>
    private sealed class ScriptedTracker(string name, int rank, params WriteKind[] kinds)
        : EntityTracker(rank)
    {
        public ScriptedTracker(string name, params WriteKind[] kinds)
            : this(name, 0, kinds) { }

        public string Name => name;

        public override WriteKindSet PossibleWrites => WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start)
        {
            for (var index = start; index < kinds.Length; index++)
            {
                if (kinds[index] == kind)
                {
                    return new PendingWrite(this, index, kind, default);
                }
            }

            return default;
        }

        public override bool HasWrite(WriteKind kind, int start) =>
            kinds.Skip(start).Contains(kind);

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => throw new System.NotSupportedException();

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
