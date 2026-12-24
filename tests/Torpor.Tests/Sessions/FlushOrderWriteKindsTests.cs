using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <summary>
/// What a flush asks its trackers for. A clean flush is where every extra question shows, and
/// counting the questions catches one without timing noise (benchmark note 0024).
/// </summary>
public sealed class FlushOrderWriteKindsTests
{
    [Test]
    public async Task TheCursorAsksTheJoinWritesForExactlyTheKindsOfJoinRows()
    {
        foreach (var kind in Enum.GetValues<WriteKind>())
        {
            await Assert
                .That(PendingWriteCursor.IsJoin(kind))
                .IsEqualTo(WriteKindSet.JoinRows.Contains(kind));
        }
    }

    [Test]
    public async Task ACleanFlushAsksEachTrackerOnceForEachKindOfItsEntityRows()
    {
        var asked = new List<string>();
        var order = Order(new CountingTracker("a", asked), new CountingTracker("b", asked));

        _ = PendingWriteCursor.WithoutGuards(order).Next();

        await Assert
            .That(string.Join(", ", asked))
            .IsEqualTo("Insert a, Insert b, Update a, Update b, Delete b, Delete a");
    }

    [Test]
    public async Task ATrackerThatWritesCollectionRowsAddsTheirKindsToTheWalk()
    {
        var asked = new List<string>();

        var order = Order(
            new CountingTracker("plain", asked),
            new CountingTracker("owner", asked, writesElementRows: true)
        );

        _ = PendingWriteCursor.WithoutGuards(order).Next();

        await Assert
            .That(string.Join(", ", asked))
            .IsEqualTo(
                "Insert plain, Insert owner, Update plain, Update owner, "
                    + "ElementDelete plain, ElementDelete owner, "
                    + "ElementInsert plain, ElementInsert owner, Delete owner, Delete plain"
            );

        await Assert.That(order.ElementWriteOwnerCount).IsEqualTo(1);
    }

    [Test]
    public async Task ATrackerPlacedAfterACleanWalkBringsItsKindsToTheNextOne()
    {
        var asked = new List<string>();
        var order = Order(new CountingTracker("plain", asked));

        _ = PendingWriteCursor.WithoutGuards(order).Next();

        await Assert.That(order.ElementWriteOwnerCount).IsEqualTo(0);

        await Assert
            .That(FlushOrder.WalkOf(order.PossibleWrites))
            .DoesNotContain(WriteKind.ElementInsert);

        order.Place(new CountingTracker("owner", asked, writesElementRows: true));
        asked.Clear();
        _ = PendingWriteCursor.WithoutGuards(order).Next();

        await Assert.That(asked).Contains("ElementInsert owner");
    }

    [Test]
    public async Task ATrackerPlacedDuringAWalkDoesNotShiftItsSteps()
    {
        var asked = new List<string>();
        var order = new FlushOrder();
        var owner = new CountingTracker("owner", asked, writesElementRows: true);

        order.Place(new CountingTracker("plain", asked, onFirstAsk: () => order.Place(owner)));

        _ = PendingWriteCursor.WithoutGuards(order).Next();

        await Assert
            .That(string.Join(", ", asked))
            .IsEqualTo(
                "Insert plain, Insert owner, Update plain, Update owner, Delete owner, Delete plain"
            );
    }

    [Test]
    public async Task EveryWriteKindHasItsPlaceInTheWalk()
    {
        var walked = new List<WriteKind>();

        for (var step = 0; step < FlushOrder.KindCount; step++)
        {
            walked.Add(FlushOrder.KindAt(step));
        }

        await Assert
            .That(walked)
            .IsEquivalentTo(
                Enum.GetValues<WriteKind>().Where(kind => kind != WriteKind.None),
                CollectionOrdering.Any
            );

        // The walks are indexed by one bit per value, so the values have no gap.
        await Assert.That((int)Enum.GetValues<WriteKind>().Max()).IsEqualTo(FlushOrder.KindCount);
    }

    [Test]
    public async Task TheSetsOfPossibleWritesCoverEveryKindInOrder()
    {
        var walked = FlushOrder.WalkOf(
            WriteKindSet.EntityRows | WriteKindSet.ElementRows | WriteKindSet.JoinRows
        );

        await Assert
            .That(walked)
            .IsEquivalentTo(
                Enumerable.Range(0, FlushOrder.KindCount).Select(FlushOrder.KindAt),
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task ACollectionOwnerThatWritesNoCollectionRowsIsNotVisitedToSettleThem()
    {
        var order = Order(new CountingTracker("owner", [], ownsCollections: true));

        await Assert.That(order.CollectionOwnerCount).IsEqualTo(1);
        await Assert.That(order.ElementWriteOwnerCount).IsEqualTo(0);
    }

    [Test]
    public async Task ALookaheadAsksOnlyForTheKindsATrackerCanWrite()
    {
        var asked = new List<string>();
        var cursor = new PendingWriteCursor(Order(new CountingTracker("a", asked)));

        _ = cursor.HasNext();

        await Assert
            .That(string.Join(", ", asked))
            .IsEqualTo("VersionOnly a, Insert a, Update a, Delete a");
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

    /// <summary>A tracker with nothing to write that records what it is asked for.</summary>
    private sealed class CountingTracker(
        string name,
        List<string> asked,
        bool writesElementRows = false,
        bool ownsCollections = false,
        Action? onFirstAsk = null
    ) : EntityTracker(0)
    {
        private Action? _onFirstAsk = onFirstAsk;

        public override bool HasCollections => ownsCollections || writesElementRows;

        public override WriteKindSet PossibleWrites =>
            writesElementRows
                ? WriteKindSet.EntityRows | WriteKindSet.ElementRows
                : WriteKindSet.EntityRows;

        public override PendingWrite NextWrite(WriteKind kind, int start)
        {
            asked.Add($"{kind} {name}");
            _onFirstAsk?.Invoke();
            _onFirstAsk = null;

            return default;
        }

        public override bool HasWrite(WriteKind kind, int start)
        {
            asked.Add($"{kind} {name}");

            return false;
        }

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => throw new NotSupportedException();

        public override void AcceptWrites() { }

        public override void RejectWrites() { }
    }
}
