using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The attribution of the bytes of reading children by phase, for the explicit report: each phase
/// runs alone, on a session of its own, after warm-up runs, as the smallest of several runs, so the
/// one-time costs are out. It reaches the session's private trackers through
/// <see cref="ReadProbeSession"/>, which is why it is not part of the pinned tests.
/// </summary>
internal static class ReadPhaseProbe
{
    /// <summary>The owners of one batched lazy load: the sample maps <c>BatchSize(25)</c>.</summary>
    public const int BatchOwners = 25;

    private static readonly ReadWorld World = new();

    /// <summary>Measures the phases of reading <paramref name="owners"/> orders' lines, <paramref name="children"/> each.</summary>
    /// <param name="owners">The orders.</param>
    /// <param name="children">The lines of each order.</param>
    /// <returns>The bytes of each phase, the smallest of several runs.</returns>
    public static ReadPhases Measure(int owners, int children) =>
        new(
            Driver: Phase(owners, children, static session => session.Drive()),
            Materialize: Phase(owners, children, static session => session.Materialize()),
            StageOnly: Phase(owners, children, static session => session.StageOnly()),
            StageAndPublishAll: Phase(owners, children, static session =>
                session.StageAndPublish(int.MaxValue)
            ),
            StageAndPublishBatches: Phase(owners, children, static session =>
                session.StageAndPublish(BatchOwners)
            ),
            Grouped: Phase(owners, children, static session => session.Grouped()),
            WithoutRemoved: Phase(owners, children, static session => session.WithoutRemoved()),
            BagFill: Phase(owners, children, static session => session.BagFill()),
            DriverOwners: Phase(owners, children, static session => session.DriveOwners()),
            StageAndPublishOwners: Phase(owners, children, static session =>
                session.StageAndPublishOwners()
            )
        );

    private static long Phase(int owners, int children, Func<ReadProbeSession, Action> step)
    {
        for (var warmup = 0; warmup < ReadMeter.Warmups; warmup++)
        {
            Once(owners, children, step);
        }

        var smallest = Once(owners, children, step);

        for (var repeat = 1; repeat < ReadMeter.Repeats; repeat++)
        {
            smallest = Math.Min(smallest, Once(owners, children, step));
        }

        return smallest;
    }

    private static long Once(int owners, int children, Func<ReadProbeSession, Action> step)
    {
        using var session = new ReadProbeSession(World, owners, children);

        return FlushMeter.BytesAllocatedBy(step(session));
    }
}
