using System.Threading.Tasks;
using Torpor.Allocations.Tests.Reads;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins what loading owners with their children allocates per child (benchmark note 0015), so a
/// later change that adds a copy, a growing set or a boxed enumerator per child fails here instead
/// of waiting for the next audit. The bytes are exact and the same on any machine, once warm-up runs
/// have paid the one-time costs, so the tolerances are small: they absorb a runtime's own growth
/// policy (the two target frameworks differ by a few bytes), not drift. The tests measure through
/// <c>Query</c>, <c>Fetch</c>, <c>List</c>, <c>Get</c> and <c>Initialize</c> only, over the scripted
/// database, with tiered compilation off (see the project file), and run one at a time.
/// </summary>
/// <remarks>
/// A child's bytes are the difference between a load of 100 and one of 10 children per owner, over
/// the number of children added, so what a call costs whatever it loads is out of it. They include
/// what the scripted driver allocates for the rows (a new string per text column, 72 B a child),
/// which the hand-written code of the benchmarks allocates as well.
/// </remarks>
[NotInParallel]
public sealed class ReadAllocationTests
{
    private const double ChildTolerance = 8;
    private const double FetchMargin = 16;

    private const string WhenItFailsForAGoodReason =
        "If the change is legitimate (a new column grows the snapshot, say), run the explicit test "
        + "ReadAllocationReport.PrintTheAttributionTables to see which phase moved, then update the "
        + "pinned number here and in docs/benchmarks/0015-read-path-allocations.md.";

    [Test]
    public async Task ListingOwnersAndLoadingTheirCollectionsLazilyInBatchesAllocatesThisPerChild()
    {
        var perChild = ReadMeter.PerChild(ReadStrategy.BatchedLazy, 100);

        await Assert
            .That(perChild)
            .IsEqualTo(413.8)
            .Within(ChildTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task ListingOwnersWithTheirCollectionsFetchedAllocatesThisPerChild()
    {
        var perChild = ReadMeter.PerChild(ReadStrategy.Fetch, 100);

        await Assert
            .That(perChild)
            .IsEqualTo(389.3)
            .Within(ChildTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    public async Task GettingOneOwnerWithItsCollectionFetchedAllocatesThisPerChild()
    {
        var few = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, 10).Total;
        var many = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, 100).Total;

        await Assert
            .That((many - few) / 90.0)
            .IsEqualTo(418.6)
            .Within(ChildTolerance)
            .Because(WhenItFailsForAGoodReason);
    }

    [Test]
    [Arguments(10)]
    [Arguments(100)]
    public async Task FetchingTheChildrenAllocatesNoMorePerChildThanLoadingThemLazilyInBatches(
        int owners
    )
    {
        var lazy = ReadMeter.PerChild(ReadStrategy.BatchedLazy, owners);
        var fetched = ReadMeter.PerChild(ReadStrategy.Fetch, owners);

        await Assert
            .That(fetched)
            .IsLessThanOrEqualTo(lazy + FetchMargin)
            .Because(
                $"a fetch allocated {fetched:F1} B per child against {lazy:F1} B for batched lazy loading of {owners} owners: "
                    + WhenItFailsForAGoodReason
            );
    }
}
