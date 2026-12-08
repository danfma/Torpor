using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// What loading owners with their children allocates on the calling thread, through the session's
/// public seams only, over the scripted database. Bytes are exact once warm-up runs have paid the
/// one-time costs; each figure is the smallest of several runs.
/// </summary>
internal static class ReadMeter
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    private static readonly ReadWorld World = new();

    /// <summary>Measures one load of <paramref name="owners"/> orders of <paramref name="children"/> lines each.</summary>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="owners">The orders.</param>
    /// <param name="children">The lines of each order.</param>
    /// <returns>The bytes of the two windows, the smallest of several runs.</returns>
    public static ReadBytes Measure(ReadStrategy strategy, int owners, int children)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            ReadShape.Run(World, strategy, owners, children);
        }

        var smallest = ReadShape.Run(World, strategy, owners, children);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = ReadBytes.Smaller(
                smallest,
                ReadShape.Run(World, strategy, owners, children)
            );
        }

        return smallest;
    }

    /// <summary>
    /// The bytes per child of a load: <c>(N=100 - N=10) / (owners * 90)</c>, so what a call costs
    /// whatever it loads is out of it.
    /// </summary>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="owners">The orders.</param>
    /// <returns>The bytes per child, the two windows together.</returns>
    public static double PerChild(ReadStrategy strategy, int owners) =>
        (Measure(strategy, owners, 100).Total - Measure(strategy, owners, 10).Total)
        / (owners * 90.0);

    /// <summary>
    /// The bytes per owner at <paramref name="children"/> lines each, the children's own bytes taken
    /// out: <c>(M=100 - M=10) / 90 - children * perChild</c>. It includes the share of each batch
    /// statement an owner carries.
    /// </summary>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="children">The lines of each order.</param>
    /// <param name="perChild">The bytes per child of the same strategy.</param>
    /// <returns>The bytes per owner.</returns>
    public static double PerOwner(ReadStrategy strategy, int children, double perChild) =>
        (Measure(strategy, 100, children).Total - Measure(strategy, 10, children).Total) / 90.0
        - children * perChild;

    /// <summary>Runs one step and returns the bytes the calling thread allocated meanwhile.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The bytes.</returns>
    public static long BytesAllocatedBy(Action step) => FlushMeter.BytesAllocatedBy(step);
}
