using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed class EntityEntryTableTests
{
    [Test]
    public async Task KeepsEveryEntryAtItsIndexWhileGrowing()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var items = new Item[10];

        for (var id = 0; id < items.Length; id++)
        {
            items[id] = new Item();
            table.AddLoaded(id, items[id], new ItemSnapshot(id));
        }

        await Assert.That(table.Count).IsEqualTo(10);

        for (var id = 0; id < items.Length; id++)
        {
            await Assert.That(table.TryFindIndex(id, out var index)).IsTrue();
            await Assert.That(index).IsEqualTo(id);
            await Assert.That(ReferenceEquals(table.EntityAt(index), items[id])).IsTrue();
            await Assert.That(table.SnapshotAt(index).Value).IsEqualTo(id);
            await Assert.That(table.StateAt(index)).IsEqualTo(EntryState.Loaded);
        }
    }

    [Test]
    public async Task TheVersionDueFlagStartsAsNoneAndSurvivesGrowing()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.SetVersionDue(0, VersionDue.Due);

        for (var id = 1; id < 20; id++)
        {
            table.AddLoaded(id, new Item(), new ItemSnapshot(id));
            await Assert.That(table.VersionDueAt(id)).IsEqualTo(VersionDue.None);
        }

        await Assert.That(table.VersionDueAt(0)).IsEqualTo(VersionDue.Due);
        await Assert.That(table.VersionDueCount).IsEqualTo(1);
    }

    [Test]
    public async Task TheVersionDueCountFollowsEveryChangeOfTheFlag()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.SetVersionDue(0, VersionDue.Due);
        table.SetVersionDue(1, VersionDue.Due);
        table.SetVersionDue(1, VersionDue.Writing);
        table.SetVersionDue(1, VersionDue.Writing);

        await Assert.That(table.VersionDueCount).IsEqualTo(2);

        table.SetVersionDue(0, VersionDue.None);
        table.SetVersionDue(0, VersionDue.None);

        await Assert.That(table.VersionDueCount).IsEqualTo(1);
    }

    [Test]
    public async Task MarkingAnEntryLoadedClearsItsVersionDueFlag()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.SetVersionDue(0, VersionDue.Writing);
        table.MarkLoaded(0, new ItemSnapshot(0));

        await Assert.That(table.VersionDueAt(0)).IsEqualTo(VersionDue.None);
        await Assert.That(table.VersionDueCount).IsEqualTo(0);
    }

    [Test]
    public async Task ForgettingAnEntryClearsItsVersionDueFlag()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.SetVersionDue(0, VersionDue.Due);
        table.Forget(0);

        await Assert.That(table.VersionDueAt(0)).IsEqualTo(VersionDue.None);
        await Assert.That(table.VersionDueCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(100)]
    public async Task ReservingRoomForMoreEntriesKeepsTheOnesTrackedAndLetsTheNextOnesFollow(
        int reserved
    )
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var first = new Item();
        var removed = new Item();

        table.AddLoaded(1, first, new ItemSnapshot(1));
        table.AddRemoved(2, removed, new ItemSnapshot(2));

        table.Reserve(reserved);

        await Assert.That(table.Count).IsEqualTo(2);
        await Assert.That(ReferenceEquals(table.EntityAt(0), first)).IsTrue();
        await Assert.That(table.SnapshotAt(0).Value).IsEqualTo(1);
        await Assert.That(table.StateAt(1)).IsEqualTo(EntryState.Removed);
        await Assert.That(table.RemovedCount).IsEqualTo(1);
        await Assert.That(table.TryFindIndex(2, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(1);

        for (var id = 10; id < 10 + reserved + 5; id++)
        {
            table.AddLoaded(id, new Item(), new ItemSnapshot(id));
        }

        await Assert.That(table.Count).IsEqualTo(2 + reserved + 5);
        await Assert.That(table.TryFindIndex(10 + reserved + 4, out var last)).IsTrue();
        await Assert.That(last).IsEqualTo(table.Count - 1);
        await Assert.That(table.SnapshotAt(last).Value).IsEqualTo(10 + reserved + 4);
    }

    [Test]
    public async Task TracksANewEntityWithoutASnapshotUntilItIsMarkedLoaded()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var item = new Item();

        table.AddNew(7, item);

        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.New);
        await Assert.That(table.TryFindIndex(7, out var index)).IsTrue();
        await Assert.That(ReferenceEquals(table.EntityAt(index), item)).IsTrue();

        table.MarkLoaded(0, new ItemSnapshot(7));

        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.Loaded);
        await Assert.That(table.SnapshotAt(0).Value).IsEqualTo(7);
    }

    [Test]
    public async Task RejectsATrackedIdentifier()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());

        await Assert
            .That(() => table.AddNew(1, new Item()))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");
    }

    [Test]
    public async Task KeepsTheIdentifierAnEntryWasTrackedWith()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(3, new Item());
        table.AddLoaded(4, new Item(), new ItemSnapshot(4));
        table.AddRemoved(5, new Item(), new ItemSnapshot(5));

        await Assert.That(table.IdAt(0)).IsEqualTo(3);
        await Assert.That(table.IdAt(1)).IsEqualTo(4);
        await Assert.That(table.IdAt(2)).IsEqualTo(5);
    }

    [Test]
    public async Task AnEntryIsUnseenOnlyWhenTheTrackerMarksItAndUntilItIsLoaded()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));

        var removed = table.AddRemoved(2, new Item(), new ItemSnapshot(2));

        await Assert.That(table.IsUnseen(0)).IsFalse();
        await Assert.That(table.IsUnseen(removed)).IsFalse();

        table.MarkUnseen(removed);

        await Assert.That(table.IsUnseen(removed)).IsTrue();

        table.MarkLoaded(removed, new ItemSnapshot(2));

        await Assert.That(table.IsUnseen(removed)).IsFalse();
    }

    [Test]
    public async Task FindsTheEntryOfAnInstanceWhateverItsIdentifierAndNotAForgottenOne()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var first = new Item();
        var second = new Item();

        table.AddLoaded(1, first, new ItemSnapshot(1));
        table.AddLoaded(2, second, new ItemSnapshot(2));

        await Assert.That(table.TryFindInstance(second, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(1);

        table.Forget(1);

        await Assert.That(table.TryFindInstance(second, out _)).IsFalse();
        await Assert.That(table.TryFindInstance(new Item(), out _)).IsFalse();
    }

    [Test]
    public async Task ForgetsAnEntryButKeepsEveryOtherIndex()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var second = new Item();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.AddLoaded(2, second, new ItemSnapshot(2));
        table.Forget(0);

        await Assert.That(table.TryFindIndex(1, out _)).IsFalse();
        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.Gone);
        await Assert.That(table.Count).IsEqualTo(2);
        await Assert.That(ReferenceEquals(table.EntityAt(1), second)).IsTrue();

        // The identifier is free: a new entity takes a new index.
        table.AddNew(1, new Item());

        await Assert.That(table.TryFindIndex(1, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(2);
    }

    [Test]
    public async Task TracksAnUntrackedEntityAsRemovedWithItsSnapshot()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var item = new Item();

        table.AddRemoved(5, item, new ItemSnapshot(5));

        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.Removed);
        await Assert.That(ReferenceEquals(table.EntityAt(0), item)).IsTrue();
        await Assert.That(table.SnapshotAt(0).Value).IsEqualTo(5);
    }

    [Test]
    public async Task CountsTheNewAndRemovedEntriesItIsGiven()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((0, 0));

        table.AddNew(2, new Item());
        table.AddNew(3, new Item());
        table.AddRemoved(4, new Item(), new ItemSnapshot(4));

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((2, 1));
    }

    [Test]
    public async Task KeepsTheCountsThroughAnInsertThatFailsThenSucceeds()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());
        table.SetState(0, EntryState.Inserting);

        await Assert.That(table.NewCount).IsEqualTo(0);

        // The flush failed: the write is pending again.
        table.SetState(0, EntryState.New);

        await Assert.That(table.NewCount).IsEqualTo(1);

        table.SetState(0, EntryState.Inserting);
        table.MarkLoaded(0, new ItemSnapshot(1));

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((0, 0));
    }

    [Test]
    public async Task KeepsTheCountsThroughADeleteThatFailsThenSucceeds()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.SetState(0, EntryState.Removed);

        await Assert.That(table.RemovedCount).IsEqualTo(1);

        table.SetState(0, EntryState.Deleting);

        await Assert.That(table.RemovedCount).IsEqualTo(0);

        table.SetState(0, EntryState.Removed);

        await Assert.That(table.RemovedCount).IsEqualTo(1);

        table.SetState(0, EntryState.Deleting);
        table.Forget(0);

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((0, 0));
    }

    [Test]
    public async Task KeepsTheCountsWhenADeleteIsCancelledOrAnAddTakenBack()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.AddNew(2, new Item());
        table.AddRemoved(3, new Item(), default);

        // Cancel the delete of a loaded entry; take back the pending Add; cancel an unseen delete,
        // which makes the entry new, then take that Add back to the unseen delete.
        table.SetState(0, EntryState.Removed);
        table.SetState(0, EntryState.Loaded);
        table.Forget(1);

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((0, 1));

        table.SetState(2, EntryState.New);

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((1, 0));

        table.SetState(2, EntryState.Removed);

        await Assert.That((table.NewCount, table.RemovedCount)).IsEqualTo((0, 1));
    }

    [Test]
    public async Task AnEntryMarkedLoadedIsNoLongerCountedAsNew()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());
        table.MarkLoaded(0, new ItemSnapshot(1));

        await Assert.That(table.NewCount).IsEqualTo(0);
    }

    [Test]
    public async Task ForgettingAnEntryTwiceCountsItOnce()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());
        table.AddNew(2, new Item());
        table.Forget(0);
        table.Forget(0);

        await Assert.That(table.NewCount).IsEqualTo(1);
    }

    [Test]
    public async Task CompactionKeepsTheOrderOfTheLiveEntriesAndRewritesTheIdentityMap()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var items = new Item[6];

        for (var id = 0; id < items.Length; id++)
        {
            items[id] = new Item();
            table.AddLoaded(id, items[id], new ItemSnapshot(id));
        }

        table.SetState(4, EntryState.Removed);
        table.MarkUnseen(4);
        table.SetVersionDue(5, VersionDue.Due);
        table.Forget(0);
        table.Forget(2);

        var map = table.Compact();

        await Assert
            .That(map)
            .IsEquivalentTo(new[] { -1, 0, -1, 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(table.Count).IsEqualTo(4);
        await Assert.That(table.TrackedCount).IsEqualTo(4);

        int[] live = [1, 3, 4, 5];

        for (var index = 0; index < live.Length; index++)
        {
            var id = live[index];

            await Assert.That(table.TryFindIndex(id, out var found)).IsTrue();
            await Assert.That(found).IsEqualTo(index);
            await Assert.That(table.EntityAt(index)).IsSameReferenceAs(items[id]);
            await Assert.That(table.SnapshotAt(index).Value).IsEqualTo(id);
            await Assert.That(table.IdAt(index)).IsEqualTo(id);
        }

        await Assert.That(table.StateAt(2)).IsEqualTo(EntryState.Removed);
        await Assert.That(table.IsUnseen(2)).IsTrue();
        await Assert.That(table.RemovedCount).IsEqualTo(1);
        await Assert.That(table.VersionDueAt(3)).IsEqualTo(VersionDue.Due);
        await Assert.That(table.VersionDueCount).IsEqualTo(1);
        await Assert.That(table.TryFindIndex(0, out _)).IsFalse();
        await Assert.That(table.TryFindIndex(2, out _)).IsFalse();
    }

    [Test]
    public async Task ATableIsSparseFromSixteenForgottenEntriesThatAreHalfOfThem()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        for (var id = 0; id < 40; id++)
        {
            table.AddLoaded(id, new Item(), new ItemSnapshot(id));
        }

        for (var id = 0; id < 19; id++)
        {
            table.Forget(id);
        }

        // 19 forgotten of 40: enough slots, but not half of the entries.
        await Assert.That(table.IsSparse).IsFalse();

        table.Forget(19);

        await Assert.That(table.IsSparse).IsTrue();

        table.Compact();

        await Assert.That(table.IsSparse).IsFalse();
        await Assert.That(table.Count).IsEqualTo(20);

        var small = new EntityEntryTable<Item, int, ItemSnapshot>();

        for (var id = 0; id < 15; id++)
        {
            small.AddLoaded(id, new Item(), new ItemSnapshot(id));
            small.Forget(id);
        }

        // Every entry forgotten, but fewer than 16: not worth a compaction.
        await Assert.That(small.IsSparse).IsFalse();
    }

    [Test]
    public async Task AnEntryAddedAfterACompactionTakesTheNextIndex()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.AddLoaded(2, new Item(), new ItemSnapshot(2));
        table.Forget(0);
        table.Compact();
        table.AddNew(3, new Item());

        await Assert.That(table.Count).IsEqualTo(2);
        await Assert.That(table.TryFindIndex(3, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(1);
        await Assert.That(table.NewCount).IsEqualTo(1);
    }

    [Test]
    public async Task ClearForgetsEveryEntryAndKeepsTheCapacity()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());
        table.AddLoaded(2, new Item(), new ItemSnapshot(2));
        table.AddRemoved(3, new Item(), new ItemSnapshot(3));
        table.SetVersionDue(1, VersionDue.Due);
        table.Clear();

        await Assert.That(table.Count).IsEqualTo(0);
        await Assert.That(table.TrackedCount).IsEqualTo(0);
        await Assert.That(table.NewCount).IsEqualTo(0);
        await Assert.That(table.RemovedCount).IsEqualTo(0);
        await Assert.That(table.VersionDueCount).IsEqualTo(0);
        await Assert.That(table.TryFindIndex(2, out _)).IsFalse();

        table.AddLoaded(2, new Item(), new ItemSnapshot(2));

        await Assert.That(table.TryFindIndex(2, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(0);
    }

    [Test]
    public async Task ForgettingAForgottenEntryLeavesTheIdentityMapAlone()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(5, new Item(), new ItemSnapshot(5));
        table.Forget(0);
        // The forgotten slot holds the default identifier, 0, which another entry now tracks.
        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.Forget(0);

        await Assert.That(table.TryFindIndex(0, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(1);
    }

    [Test]
    public async Task ATableOfReadOnlyEntriesNeverAllocatesItsSnapshotArray()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        for (var id = 0; id < 20; id++)
        {
            table.AddReadOnly(id, new Item());
        }

        table.AddRemoved(20, new Item());

        await Assert.That(table.ReadOnlyCount).IsEqualTo(20);
        await Assert.That(table.IsReadOnly(0)).IsTrue();
        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.Loaded);
        await Assert.That(table.SnapshotCapacity).IsEqualTo(0);

        for (var id = 0; id < 18; id++)
        {
            table.Forget(id);
        }

        table.Compact();
        table.Clear();

        await Assert.That(table.ReadOnlyCount).IsEqualTo(0);
        await Assert.That(table.SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    public async Task TheFirstSnapshotOrNewEntryAllocatesTheArrayAtTheTablesCapacity()
    {
        var loaded = new EntityEntryTable<Item, int, ItemSnapshot>();

        loaded.AddReadOnly(1, new Item());
        loaded.AddLoaded(2, new Item(), new ItemSnapshot(2));

        await Assert.That(loaded.SnapshotCapacity).IsGreaterThanOrEqualTo(2);
        await Assert.That(loaded.SnapshotAt(1).Value).IsEqualTo(2);

        var added = new EntityEntryTable<Item, int, ItemSnapshot>();

        added.AddNew(1, new Item());

        // An insert's accept writes the snapshot, so the array comes with the entry, not later.
        await Assert.That(added.SnapshotCapacity).IsGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task MarkingAnEntryReadOnlyCountsItOnceAndResetsItsSnapshot()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.MarkReadOnly(0);
        table.MarkReadOnly(0);

        await Assert.That(table.IsReadOnly(0)).IsTrue();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(1);
        await Assert.That(table.SnapshotAt(0)).IsEqualTo(default(ItemSnapshot));

        table.MarkWritable(0, new ItemSnapshot(7));

        await Assert.That(table.IsReadOnly(0)).IsFalse();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(0);
        await Assert.That(table.SnapshotAt(0).Value).IsEqualTo(7);
    }

    [Test]
    public async Task MarkingAnEntryReadOnlyDropsAGuardThatIsDueButNotOneBeingWritten()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(0, new Item(), new ItemSnapshot(0));
        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.SetVersionDue(0, VersionDue.Due);
        table.SetVersionDue(1, VersionDue.Writing);
        table.MarkReadOnly(0);
        table.MarkReadOnly(1);

        await Assert.That(table.VersionDueAt(0)).IsEqualTo(VersionDue.None);
        await Assert.That(table.VersionDueAt(1)).IsEqualTo(VersionDue.Writing);
        await Assert.That(table.VersionDueCount).IsEqualTo(1);
    }

    [Test]
    public async Task MarkingAnEntryWritableTwiceCountsItOnce()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddReadOnly(0, new Item());
        table.AddReadOnly(1, new Item());
        table.MarkWritable(0, new ItemSnapshot(0));
        table.MarkWritable(0);
        table.MarkWritable(0, new ItemSnapshot(0));

        await Assert.That(table.IsReadOnly(0)).IsFalse();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(1);
    }

    [Test]
    public async Task AReadOnlyEntryKeepsItsFlagThroughADeleteAndALoadedAcceptWithoutASnapshot()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddReadOnly(1, new Item());
        table.SetState(0, EntryState.Removed);

        await Assert.That(table.IsReadOnly(0)).IsTrue();

        table.MarkLoaded(0);

        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.Loaded);
        await Assert.That(table.IsReadOnly(0)).IsTrue();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(1);
        await Assert.That(table.SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    public async Task ForgettingAReadOnlyEntryUncountsItOnceAndClearsItsFlag()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddReadOnly(1, new Item());
        table.AddReadOnly(2, new Item());
        table.Forget(0);
        table.Forget(0);

        await Assert.That(table.ReadOnlyCount).IsEqualTo(1);
        await Assert.That(table.IsReadOnly(0)).IsFalse();
        await Assert.That(table.IsReadOnly(1)).IsTrue();
    }

    [Test]
    public async Task CompactionMovesTheFlagsAndSnapshotsWithTheirEntriesAndKeepsTheReadOnlyCount()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        for (var id = 0; id < 8; id++)
        {
            if (id % 2 == 0)
            {
                table.AddReadOnly(id, new Item());
            }
            else
            {
                table.AddLoaded(id, new Item(), new ItemSnapshot(id));
            }
        }

        table.Forget(0);
        table.Forget(1);
        table.Forget(2);
        table.Compact();

        await Assert.That(table.ReadOnlyCount).IsEqualTo(2);

        for (var id = 3; id < 8; id++)
        {
            await Assert.That(table.TryFindIndex(id, out var index)).IsTrue();
            await Assert.That(table.IsReadOnly(index)).IsEqualTo(id % 2 == 0);

            if (id % 2 == 1)
            {
                await Assert.That(table.SnapshotAt(index).Value).IsEqualTo(id);
            }
        }
    }

    [Test]
    public async Task ClearResetsTheReadOnlyCountAndKeepsAnAllocatedSnapshotArray()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddReadOnly(1, new Item());
        table.AddLoaded(2, new Item(), new ItemSnapshot(2));

        var capacity = table.SnapshotCapacity;

        table.Clear();

        await Assert.That(table.ReadOnlyCount).IsEqualTo(0);
        await Assert.That(table.SnapshotCapacity).IsEqualTo(capacity);

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));

        await Assert.That(table.IsReadOnly(0)).IsFalse();
    }

    [Test]
    public async Task ANewReadOnlyEntryAndARemovedOneMadeReadOnlyAndThenNewNeverAllocateTheArray()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNewReadOnly(1, new Item());
        table.AddReadOnly(2, new Item());

        var unseen = table.AddRemoved(3, new Item());

        table.MarkUnseen(unseen);
        table.MarkReadOnly(unseen);
        table.MarkNew(unseen);

        await Assert.That(table.IsReadOnly(0)).IsTrue();
        await Assert.That(table.IsReadOnly(1)).IsTrue();
        await Assert.That(table.IsReadOnly(unseen)).IsTrue();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(3);
        await Assert.That(table.NewCount).IsEqualTo(2);

        // The flush's accept of a read-only insert takes no snapshot either.
        table.MarkLoaded(0);
        table.MarkLoaded(unseen);

        await Assert.That(table.IsReadOnly(0)).IsTrue();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(3);
        await Assert.That(table.SnapshotCapacity).IsEqualTo(0);
    }

    [Test]
    public async Task ANewEntryIsWritableAndAllocatesTheArrayForItsInsert()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddNew(1, new Item());

        await Assert.That(table.IsReadOnly(0)).IsFalse();
        await Assert.That(table.ReadOnlyCount).IsEqualTo(0);
        await Assert.That(table.SnapshotCapacity).IsGreaterThanOrEqualTo(1);
    }

    private sealed class Item;

    private readonly record struct ItemSnapshot(int Value);
}
