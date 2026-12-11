using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Tests.Sessions;

public sealed class StagedEntitiesTests
{
    [Test]
    [Arguments(1)]
    [Arguments(4)]
    [Arguments(5)]
    [Arguments(507)]
    [Arguments(508)]
    [Arguments(509)]
    [Arguments(5000)]
    [Arguments(11772)]
    [Arguments(11773)]
    [Arguments(20000)]
    [Arguments(100000)]
    public async Task KeepsEveryStagedEntityInRowOrderAndFindsItByItsIdentifier(int count)
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();
        var items = new Item[count];

        staged.Open();

        for (var id = 0; id < count; id++)
        {
            items[id] = new Item();
            staged.Add(id * 7, items[id], new ItemSnapshot(id));
        }

        await Assert.That(staged.Count).IsEqualTo(count);

        for (var index = 0; index < count; index++)
        {
            var entry = staged.At(index);

            await Assert.That(entry.Id).IsEqualTo(index * 7);
            await Assert.That(ReferenceEquals(entry.Entity, items[index])).IsTrue();
            await Assert.That(entry.Snapshot.Value).IsEqualTo(index);
            await Assert.That(staged.Contains(index * 7)).IsTrue();
            await Assert.That(staged.TryFind(index * 7, out var found)).IsTrue();
            await Assert.That(ReferenceEquals(found, items[index])).IsTrue();
        }

        await Assert.That(staged.Contains(-1)).IsFalse();
        await Assert.That(staged.Contains(1)).IsFalse();
        await Assert.That(staged.TryFind(count * 7, out _)).IsFalse();
    }

    [Test]
    [Arguments(3, 4)]
    [Arguments(11, 12)]
    [Arguments(507, 508)]
    [Arguments(1019, 1020)]
    [Arguments(1531, 1532)]
    public async Task KeepsTheEntriesOnBothSidesOfAChunkBoundaryApart(int last, int first)
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();

        for (var id = 0; id <= first; id++)
        {
            staged.Add(id, new Item(), new ItemSnapshot(id));
        }

        await Assert.That(staged.At(last).Snapshot.Value).IsEqualTo(last);
        await Assert.That(staged.At(first).Snapshot.Value).IsEqualTo(first);
        await Assert.That(staged.At(last).Id).IsEqualTo(last);
        await Assert.That(staged.At(first).Id).IsEqualTo(first);
    }

    [Test]
    public async Task FindsNothingInASetThatHoldsNothing()
    {
        var staged = new StagedEntities<Item, string, ItemSnapshot>();

        await Assert.That(staged.Contains("a")).IsFalse();
        await Assert.That(staged.TryFind("a", out var found)).IsFalse();
        await Assert.That(found).IsNull();
    }

    [Test]
    public async Task KeepsEntitiesOfReferenceTypeIdentifiersApart()
    {
        var staged = new StagedEntities<Item, string, ItemSnapshot>();
        var first = new Item();
        var second = new Item();

        staged.Open();
        staged.Add("a", first, new ItemSnapshot(1));
        staged.Add(new string('b', 1), second, new ItemSnapshot(2));

        await Assert.That(staged.TryFind("a", out var one)).IsTrue();
        await Assert.That(ReferenceEquals(one, first)).IsTrue();
        await Assert.That(staged.TryFind("b", out var two)).IsTrue();
        await Assert.That(ReferenceEquals(two, second)).IsTrue();
    }

    [Test]
    public async Task RefusesAnIdentifierThatIsStagedAlreadyAsADictionaryDoes()
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();
        staged.Add(1, new Item(), new ItemSnapshot(1));

        await Assert
            .That(() => staged.Add(1, new Item(), new ItemSnapshot(2)))
            .Throws<ArgumentException>();

        await Assert.That(staged.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ClosingEmptiesTheSetAndLetsTheNextCallStageTheSameIdentifiersAgain()
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();

        for (var id = 0; id < 1000; id++)
        {
            staged.Add(id, new Item(), new ItemSnapshot(id));
        }

        staged.Close();

        await Assert.That(staged.IsOpen).IsFalse();
        await Assert.That(staged.Count).IsEqualTo(0);
        await Assert.That(staged.Contains(0)).IsFalse();
        await Assert.That(staged.Contains(999)).IsFalse();

        staged.Open();

        for (var id = 0; id < 1000; id++)
        {
            staged.Add(id, new Item(), new ItemSnapshot(-id));
        }

        await Assert.That(staged.Count).IsEqualTo(1000);
        await Assert.That(staged.At(999).Snapshot.Value).IsEqualTo(-999);
        await Assert.That(staged.TryFind(500, out _)).IsTrue();
    }

    [Test]
    public async Task ClosingLetsGoOfTheStagedEntities()
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();

        var weak = StageOne(staged);

        staged.Close();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        await Assert.That(weak.IsAlive).IsFalse();
    }

    [Test]
    public async Task OpeningASetThatIsOpenThrowsAndKeepsItsEntities()
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();
        staged.Add(1, new Item(), new ItemSnapshot(1));

        await Assert.That(() => staged.Open()).Throws<InvalidOperationException>();
        await Assert.That(staged.Count).IsEqualTo(1);
        await Assert.That(staged.IsOpen).IsTrue();
    }

    // A call resolves its mode once and its fetches read in it (ADR-0032, Decisions 3 and 4), so
    // no call stages one type in two trackings: the set holds one and refuses a second as a broken
    // invariant, leaving what it holds as it was.
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RefusesARowOfOneCallInASecondTrackingAndKeepsItsEntities(bool readOnlyFirst)
    {
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        staged.Open();

        if (readOnlyFirst)
        {
            staged.AddReadOnly(1, new Item());
        }
        else
        {
            staged.Add(1, new Item(), new ItemSnapshot(1));
        }

        var second = readOnlyFirst
            ? () => staged.Add(2, new Item(), new ItemSnapshot(2))
            : (Action)(() => staged.AddReadOnly(2, new Item()));

        await Assert
            .That(second)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("two trackings");
        await Assert.That(staged.Count).IsEqualTo(1);
        await Assert.That(staged.Contains(2)).IsFalse();
        await Assert
            .That(staged.Tracking)
            .IsEqualTo(readOnlyFirst ? EntityTracking.ReadOnly : EntityTracking.Writable);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference StageOne(StagedEntities<Item, int, ItemSnapshot> staged)
    {
        var item = new Item();

        staged.Add(1, item, new ItemSnapshot(1));

        return new WeakReference(item);
    }

    private sealed class Item;

    private readonly record struct ItemSnapshot(int Value);
}
