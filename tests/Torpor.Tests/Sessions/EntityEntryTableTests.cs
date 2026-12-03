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

    private sealed class Item;

    private readonly record struct ItemSnapshot(int Value);
}
