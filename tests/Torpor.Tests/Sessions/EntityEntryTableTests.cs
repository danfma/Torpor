using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;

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
    public async Task TracksANewEntityWithoutASnapshotUntilItIsMarkedLoaded()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var item = new Item();

        table.AddNew(7, item);

        await Assert.That(table.StateAt(0)).IsEqualTo(EntryState.New);
        await Assert.That(table.TryFind(7, out Item? found)).IsTrue();
        await Assert.That(ReferenceEquals(found, item)).IsTrue();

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
    public async Task FindsARemovedEntryWithoutItsEntity()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.SetState(0, EntryState.Removed);

        await Assert.That(table.TryFind(1, out Item? found)).IsTrue();
        await Assert.That(found).IsNull();
        await Assert.That(table.TryFindIndex(1, out var index)).IsTrue();
        await Assert.That(index).IsEqualTo(0);
    }

    [Test]
    public async Task FindsAnEntryBeingDeletedWithoutItsEntity()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.SetState(0, EntryState.Deleting);

        await Assert.That(table.TryFind(1, out Item? found)).IsTrue();
        await Assert.That(found).IsNull();
    }

    [Test]
    public async Task ForgetsAnEntryButKeepsEveryOtherIndex()
    {
        var table = new EntityEntryTable<Item, int, ItemSnapshot>();
        var second = new Item();

        table.AddLoaded(1, new Item(), new ItemSnapshot(1));
        table.AddLoaded(2, second, new ItemSnapshot(2));
        table.Forget(0, 1);

        await Assert.That(table.TryFind(1, out Item? _)).IsFalse();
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

    private sealed class Item;

    private readonly record struct ItemSnapshot(int Value);
}
