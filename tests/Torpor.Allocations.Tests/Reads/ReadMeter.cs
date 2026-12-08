using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// What loading owners with their children allocates on the calling thread, through the session's
/// public seams only, over the scripted database. Bytes are exact once warm-up runs have paid the
/// one-time costs; each figure is the smallest of several runs.
/// </summary>
internal static class ReadMeter
{
    /// <summary>The runs before the first measured one, which pay the one-time costs.</summary>
    public const int Warmups = 4;

    /// <summary>The measured runs of which the smallest is kept.</summary>
    public const int Repeats = 3;

    /// <summary>The children per owner of the small load a per-child figure is the difference from.</summary>
    public const int FewChildren = 10;

    /// <summary>The children per owner of the large load of that difference.</summary>
    public const int ManyChildren = 100;

    /// <summary>The owners of the small load a per-owner figure is the difference from.</summary>
    public const int FewOwners = 10;

    /// <summary>The owners of the large load of that difference.</summary>
    public const int ManyOwners = 100;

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
    /// The bytes per child of a load: the difference of the loads of <see cref="ManyChildren"/> and
    /// <see cref="FewChildren"/> children per owner over the children added, so what a call costs
    /// whatever it loads is out of it.
    /// </summary>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="owners">The orders.</param>
    /// <returns>The bytes per child, the two windows together.</returns>
    public static double PerChild(ReadStrategy strategy, int owners) =>
        (
            Measure(strategy, owners, ManyChildren).Total
            - Measure(strategy, owners, FewChildren).Total
        ) / (double)(owners * (ManyChildren - FewChildren));

    /// <summary>
    /// The bytes per owner at <paramref name="children"/> lines each, the children's own bytes taken
    /// out: the difference of the loads of <see cref="ManyOwners"/> and <see cref="FewOwners"/> owners
    /// over the owners added, less <c>children * perChild</c>. It includes the share of each batch
    /// statement an owner carries.
    /// </summary>
    /// <param name="strategy">How the children are loaded.</param>
    /// <param name="children">The lines of each order.</param>
    /// <param name="perChild">The bytes per child of the same strategy.</param>
    /// <returns>The bytes per owner.</returns>
    public static double PerOwner(ReadStrategy strategy, int children, double perChild) =>
        (
            (
                Measure(strategy, ManyOwners, children).Total
                - Measure(strategy, FewOwners, children).Total
            ) / (double)(ManyOwners - FewOwners)
        ) - (children * perChild);
}
