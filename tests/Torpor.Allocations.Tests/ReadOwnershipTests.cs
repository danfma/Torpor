using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Allocations.Tests.Reads;

namespace Torpor.Allocations.Tests;

/// <summary>
/// A collection a load fills owns its list: two owners that have no children must not share one, or
/// a child added to one would appear in the other.
/// </summary>
[NotInParallel]
public sealed class ReadOwnershipTests
{
    private const int Owners = 3;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OwnersWithNoChildrenGetListsOfTheirOwn(bool fetched)
    {
        var world = new ReadWorld();
        var keys = ReadWorld.KeysOf(Owners);

        using var session = world.OpenSession(Owners, 0);

        var criteria = session
            .Query<Order>()
            .Where(OrderColumns.Id.In(keys))
            .OrderBy(OrderColumns.Id);

        var orders = fetched ? criteria.Fetch(OrderAssociations.Lines).List() : criteria.List();

        if (!fetched)
        {
            // One initialization loads the three collections in one batch (BatchSize 25) and hands each
            // owner the list of its own rows; the others are never initialized here.
            session.Initialize(orders[0].Lines);
        }

        orders[0].AddLine(new OrderLine(Guid.NewGuid(), "added to the first order only", 1));

        await Assert.That(orders[0].Lines.Count()).IsEqualTo(1);
        await Assert.That(orders[1].Lines.Count()).IsEqualTo(0);
        await Assert.That(orders[2].Lines.Count()).IsEqualTo(0);
    }
}
