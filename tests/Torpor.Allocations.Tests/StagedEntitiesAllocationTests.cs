using System;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins what the staging set of a query call keeps from one call to the next on a session: its
/// storage. The first call of a session pays for the rows it stages; a later call of the same size
/// or smaller allocates nothing for them. (The set lives on the tracker until the session is
/// disposed, as the list and dictionary it replaced did, so a second call allocating nothing is the
/// reuse, not a new feature; what is new is that the first call no longer pays for doubling.)
/// </summary>
[NotInParallel]
public sealed class StagedEntitiesAllocationTests
{
    private const int Rows = 10_000;
    private const int FewRows = 10;

    /// <summary>The 16 B slot of the test's entity (an int identifier, a reference and an int snapshot): the least the first call allocates a row.</summary>
    private const long LeastBytesPerRowOnTheFirstCall = 16;

    [Test]
    public async Task ASetThatWasClosedStagesTheSameNumberOfRowsAgainWithoutAllocating()
    {
        var items = ItemsOf(Rows);
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        var first = BytesToStage(staged, items, Rows);
        var second = BytesToStage(staged, items, Rows);

        await Assert
            .That(first)
            .IsGreaterThanOrEqualTo(Rows * LeastBytesPerRowOnTheFirstCall)
            .Because("the first call holds the rows it stages");

        await Assert
            .That(second)
            .IsEqualTo(0)
            .Because("the second call reuses the first's storage");
    }

    [Test]
    public async Task ASetThatWasClosedAfterALargeCallStagesFewRowsWithoutAllocating()
    {
        var items = ItemsOf(Rows);
        var staged = new StagedEntities<Item, int, ItemSnapshot>();

        BytesToStage(staged, items, Rows);

        var small = BytesToStage(staged, items, FewRows);

        await Assert.That(small).IsEqualTo(0);
    }

    private static long BytesToStage(
        StagedEntities<Item, int, ItemSnapshot> staged,
        Item[] items,
        int rows
    )
    {
        staged.Open();

        var bytes = FlushMeter.BytesAllocatedBy(() =>
        {
            for (var id = 0; id < rows; id++)
            {
                staged.Add(id, items[id], new ItemSnapshot(id));
            }
        });

        staged.Close();

        return bytes;
    }

    private static Item[] ItemsOf(int count)
    {
        var items = new Item[count];

        for (var index = 0; index < count; index++)
        {
            items[index] = new Item();
        }

        return items;
    }

    private sealed class Item;

    private readonly record struct ItemSnapshot(int Value);
}
