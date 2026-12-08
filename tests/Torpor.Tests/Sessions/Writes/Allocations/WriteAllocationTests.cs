using System;
using System.Threading.Tasks;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// Pins what a many-write flush allocates per entity (benchmark note 0014), so a later change that
/// adds a per-write array, closure, boxing or copy fails here instead of waiting for the next audit.
/// The bytes are exact and the same on any machine, so the tolerances are small: they absorb a
/// runtime's own growth policy (the two target frameworks differ by a few bytes), not drift.
/// </summary>
/// <remarks>
/// "Own" is the whole public <c>Flush</c> minus what the scripted driver allocates for the same
/// batch commands (a real driver allocates its own there). The table of the entity entries grows by
/// doubling, so tracking an entity costs a few hundred bytes whatever the flush does; that is pinned
/// too, because it is the largest part of the cost Torpor controls. When a mapping gains a column
/// the snapshot grows and these numbers move: re-measure with <see cref="WriteAllocationReport"/>
/// and update them with the note, do not widen the tolerance.
/// </remarks>
public sealed class WriteAllocationTests
{
    private const double OwnTolerance = 8;
    private const double TrackingTolerance = 0.05;

    [Test]
    public async Task FlushingNewOrdersAllocatesOnlyTheCascadePassOfTheirCollectionPerOrder()
    {
        var allocation = PerEntity(WriteShape.Orders, modified: false);

        await Assert.That(allocation.Own).IsEqualTo(20.7).Within(OwnTolerance);
        await Assert.That(allocation.Tracking).IsEqualTo(528.2).Within(528.2 * TrackingTolerance);
    }

    [Test]
    public async Task FlushingModifiedOrdersAllocatesNothingPerOrderBecauseTheirWritesAreChecked()
    {
        var allocation = PerEntity(WriteShape.Orders, modified: true);

        await Assert.That(allocation.Own).IsEqualTo(0).Within(OwnTolerance);
    }

    [Test]
    public async Task FlushingNewEntitiesWithNothingAttachedAllocatesNothingPerEntityBeyondTheirTracking()
    {
        var allocation = PerEntity(WriteShape.Tags, modified: false);

        await Assert.That(allocation.Own).IsEqualTo(0).Within(OwnTolerance);
        await Assert.That(allocation.Tracking).IsEqualTo(245.2).Within(245.2 * TrackingTolerance);
    }

    [Test]
    public async Task FlushingModifiedEntitiesWithNothingAttachedAllocatesNothingPerEntity()
    {
        var allocation = PerEntity(WriteShape.Tags, modified: true);

        await Assert.That(allocation.Own).IsEqualTo(0).Within(OwnTolerance);
    }

    private static (double Own, double Tracking) PerEntity(WriteShape shape, bool modified)
    {
        var few = WriteAllocationProbe.Measure(shape, 10, modified);
        var many = WriteAllocationProbe.Measure(shape, 100, modified);

        return (Own: (Own(many) - Own(few)) / 90.0, Tracking: (many.Add - few.Add) / 90.0);
    }

    private static long Own(FlushAllocation allocation) => allocation.Flush - allocation.Driver;
}
