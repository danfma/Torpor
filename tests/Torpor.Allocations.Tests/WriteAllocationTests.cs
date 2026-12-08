using System.Threading.Tasks;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins what a many-write flush allocates per entity (benchmark note 0014), so a later change that
/// adds a per-write array, closure, boxing or copy fails here instead of waiting for the next audit.
/// The bytes are exact and the same on any machine, so the tolerances are small: they absorb a
/// runtime's own growth policy (the two target frameworks differ by a few bytes), not drift. The
/// tests measure through <c>Add</c> and <c>Flush</c> only, over the scripted driver, with tiered
/// compilation off (see the project file), and run one at a time: the shapes share a factory.
/// </summary>
/// <remarks>
/// "Own" is the whole public <c>Flush</c> minus what the scripted driver allocates for the same
/// batch commands (a real driver allocates its own there). The table of the entity entries grows by
/// doubling, so tracking an entity costs a few hundred bytes whatever the flush does; that is pinned
/// too, because it is the largest part of the cost Torpor controls.
/// </remarks>
[NotInParallel]
public sealed class WriteAllocationTests
{
    private const double OwnTolerance = 8;
    private const double TrackingTolerance = 0.05;

    private const string WhenItFailsForAGoodReason =
        "If the change is legitimate (a new column grows the snapshot, say), run the explicit test "
        + "WriteAllocationReport.PrintTheAttributionTable to see which phase moved, then update the "
        + "pinned number here and in docs/benchmarks/0014-write-path-allocations.md.";

    [Test]
    public async Task FlushingNewOrdersAllocatesOnlyTheCascadePassOfTheirCollectionPerOrder()
    {
        var allocation = FlushMeter.PerEntity(WriteShape.Orders, modified: false);

        await Assert
            .That(allocation.Own)
            .IsEqualTo(20.7)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);

        await Assert
            .That(allocation.Tracking)
            .IsEqualTo(528.2)
            .Within(528.2 * TrackingTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task FlushingModifiedOrdersAllocatesNothingPerOrderBecauseTheirWritesAreChecked()
    {
        var allocation = FlushMeter.PerEntity(WriteShape.Orders, modified: true);

        await Assert
            .That(allocation.Own)
            .IsEqualTo(0)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task FlushingNewEntitiesWithNothingAttachedAllocatesNothingPerEntityBeyondTheirTracking()
    {
        var allocation = FlushMeter.PerEntity(WriteShape.Tags, modified: false);

        await Assert
            .That(allocation.Own)
            .IsEqualTo(0)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);

        await Assert
            .That(allocation.Tracking)
            .IsEqualTo(245.2)
            .Within(245.2 * TrackingTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task FlushingModifiedEntitiesWithNothingAttachedAllocatesNothingPerEntity()
    {
        var allocation = FlushMeter.PerEntity(WriteShape.Tags, modified: true);

        await Assert
            .That(allocation.Own)
            .IsEqualTo(0)
            .Within(OwnTolerance)
            .Because(WhenItFailsForAGoodReason);
    }
}
