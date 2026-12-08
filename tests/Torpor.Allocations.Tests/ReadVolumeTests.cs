using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Allocations.Tests.Reads;

namespace Torpor.Allocations.Tests;

/// <summary>
/// A plain <c>List</c> outside an explicit transaction stages every row it reads, so the staging set
/// must hold any number of rows; these tests read more than a few chunks of it.
/// </summary>
[NotInParallel]
public sealed class ReadVolumeTests
{
    private const int RowsBeyondTheFirstChunks = 12_000;

    [Test]
    public async Task AListOfMoreRowsThanTheFirstStagingChunksHoldReturnsAndTracksEveryEntity()
    {
        var world = new ReadWorld();
        var keys = ReadWorld.KeysOf(RowsBeyondTheFirstChunks);

        using var session = world.OpenSession(RowsBeyondTheFirstChunks, 0);

        var orders = session
            .Query<Order>()
            .Where(OrderColumns.Id.In(keys))
            .OrderBy(OrderColumns.Id)
            .List();

        await Assert.That(orders).Count().IsEqualTo(RowsBeyondTheFirstChunks);

        foreach (var index in new[] { 0, 507, 508, 11_771, 11_772, RowsBeyondTheFirstChunks - 1 })
        {
            var tracked = session.Get<Order, OrderId>(keys[index]);

            await Assert.That(ReferenceEquals(tracked, orders[index])).IsTrue();
        }
    }
}
