using System;
using System.Globalization;
using System.Threading.Tasks;
using Torpor.Allocations.Tests.Reads;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Prints the attribution tables of benchmark note 0015, phase by phase. Not part of the gate: it
/// asserts nothing, and it reaches into the session's private trackers, so a rename breaks it and
/// not the pinned tests. Run it when a pin fails for a legitimate reason, to see which phase moved:
/// <c>dotnet test --project tests/Torpor.Allocations.Tests -c Release -f net10.0 --treenode-filter
/// "/*/*/ReadAllocationReport/*" -- --output Detailed</c> (the tables go to the error stream).
/// </summary>
[NotInParallel]
public sealed class ReadAllocationReport
{
    private static readonly int[] OwnerCounts = [ReadMeter.FewOwners, ReadMeter.ManyOwners];
    private static readonly int[] ChildCounts = [ReadMeter.FewChildren, ReadMeter.ManyChildren];

    [Test]
    [Explicit]
    public Task PrintTheAttributionTables()
    {
        PrintTotals();
        PrintPhases(ReadMeter.ManyOwners, ReadMeter.FewChildren);
        PrintPhases(ReadMeter.ManyOwners, ReadMeter.ManyChildren);
        PrintPhases(1, ReadMeter.FewChildren);
        PrintPhases(1, ReadMeter.ManyChildren);
        PrintHandWritten();

        return Task.CompletedTask;
    }

    private static void PrintTotals()
    {
        Line(
            "== public seams: bytes (query window + loading window) per strategy, M owners x N children"
        );

        foreach (var strategy in new[] { ReadStrategy.BatchedLazy, ReadStrategy.Fetch })
        {
            PrintLoads(strategy);
            PrintPerChild(strategy);
        }

        PrintGetWithFetch();
    }

    private static void PrintLoads(ReadStrategy strategy)
    {
        foreach (var owners in OwnerCounts)
        {
            foreach (var children in ChildCounts)
            {
                var bytes = ReadMeter.Measure(strategy, owners, children);

                Numbers(
                    $"  {strategy, -13} M={owners, 3} N={children, 3}  query {bytes.Query, 9}  loading {bytes.Loading, 9}  total {bytes.Total, 9}"
                );
            }
        }
    }

    private static void PrintPerChild(ReadStrategy strategy)
    {
        var few = ReadMeter.PerChild(strategy, ReadMeter.FewOwners);
        var many = ReadMeter.PerChild(strategy, ReadMeter.ManyOwners);
        var ownerAtFew = ReadMeter.PerOwner(strategy, ReadMeter.FewChildren, many);
        var ownerAtMany = ReadMeter.PerOwner(strategy, ReadMeter.ManyChildren, many);

        Numbers(
            $"  {strategy, -13} per child: {few, 7:F1} B (M={ReadMeter.FewOwners}), {many, 7:F1} B (M={ReadMeter.ManyOwners}); per owner at N={ReadMeter.FewChildren} / N={ReadMeter.ManyChildren}: {ownerAtFew, 7:F1} / {ownerAtMany, 7:F1} B"
        );
    }

    private static void PrintGetWithFetch()
    {
        var few = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, ReadMeter.FewChildren).Total;
        var many = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, ReadMeter.ManyChildren).Total;
        var perChild = (many - few) / (double)(ReadMeter.ManyChildren - ReadMeter.FewChildren);
        var fixedBytes = few - (ReadMeter.FewChildren * perChild);

        Numbers(
            $"  GetWithFetch   N={ReadMeter.FewChildren} {few, 9}  N={ReadMeter.ManyChildren} {many, 9}  per child {perChild, 7:F1} B; fixed {fixedBytes, 7:F0} B"
        );
    }

    private static void PrintPhases(int owners, int children)
    {
        var phases = ReadPhaseProbe.Measure(owners, children);
        var rows = owners * children;

        Numbers(
            $"== phases over {owners} owners x {children} children = {rows} rows (total bytes, then per row)"
        );

        (string Phase, long Bytes)[] table =
        [
            ("driver: every column of every row, kept nowhere", phases.Driver),
            ("materialize: hydrate + snapshot + entry table (no staging)", phases.Materialize),
            ("stage into one set, nothing published", phases.StageOnly),
            ("stage + publish, one call of all the owners (fetch)", phases.StageAndPublishAll),
            (
                $"stage + publish, calls of {ReadPhaseProbe.BatchOwners} owners (batched lazy)",
                phases.StageAndPublishBatches
            ),
            ("stage + group by owner (GroupedEntityList), nothing published", phases.Grouped),
            ("check of each list for deleted children (WithoutRemoved)", phases.WithoutRemoved),
            ("fill the bags (snapshot + the bag's own list)", phases.BagFill),
        ];

        foreach (var (phase, bytes) in table)
        {
            Row(phase, bytes, rows);
        }

        Numbers(
            $"  owners: driver {phases.DriverOwners, 8} B, stage + publish {phases.StageAndPublishOwners, 8} B  = {phases.DriverOwners / (double)owners, 7:F1} / {phases.StageAndPublishOwners / (double)owners, 7:F1} B per owner"
        );
    }

    private static void PrintHandWritten()
    {
        Line("== hand-written control over the same rows (records, one dictionary), total bytes");

        foreach (var owners in OwnerCounts)
        {
            foreach (var children in ChildCounts)
            {
                var bytes = HandWrittenRead.Measure(owners, children);
                var perChild = bytes / (double)(owners * children);

                Numbers($"  M={owners, 3} N={children, 3}  {bytes, 9}  ({perChild, 7:F1} B/child)");
            }
        }
    }

    private static void Row(string phase, long bytes, int rows) =>
        Numbers($"  {phase, -66} {bytes, 10}  {bytes / (double)rows, 8:F1} B/row");

    private static void Line(string text) => Console.Error.WriteLine(text);

    /// <summary>Prints a line whose numbers are formatted with the invariant culture, not the machine's.</summary>
    private static void Numbers(FormattableString text) =>
        Console.Error.WriteLine(text.ToString(CultureInfo.InvariantCulture));
}
