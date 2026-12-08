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
    [Test]
    [Explicit]
    public Task PrintTheAttributionTables()
    {
        PrintTotals();
        PrintPhases(100, 10);
        PrintPhases(100, 100);
        PrintPhases(1, 10);
        PrintPhases(1, 100);
        PrintHandWritten();

        return Task.CompletedTask;
    }

    private static void PrintTotals()
    {
        Console.Error.WriteLine(
            "== public seams: bytes (query window + loading window) per strategy, M owners x N children"
        );

        foreach (var strategy in new[] { ReadStrategy.BatchedLazy, ReadStrategy.Fetch })
        {
            foreach (var owners in new[] { 10, 100 })
            {
                foreach (var children in new[] { 10, 100 })
                {
                    var bytes = ReadMeter.Measure(strategy, owners, children);

                    Line(
                        $"  {strategy, -13} M={owners, 3} N={children, 3}  query {bytes.Query, 9}  loading {bytes.Loading, 9}  total {bytes.Total, 9}"
                    );
                }
            }

            var perChild10 = ReadMeter.PerChild(strategy, 10);
            var perChild100 = ReadMeter.PerChild(strategy, 100);

            Line(
                $"  {strategy, -13} per child: {perChild10, 7:F1} B (M=10), {perChild100, 7:F1} B (M=100); per owner at N=10 / N=100: {ReadMeter.PerOwner(strategy, 10, perChild100), 7:F1} / {ReadMeter.PerOwner(strategy, 100, perChild100), 7:F1} B"
            );
        }

        var few = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, 10).Total;
        var many = ReadMeter.Measure(ReadStrategy.GetWithFetch, 1, 100).Total;

        Line(
            $"  GetWithFetch   N= 10 {few, 9}  N=100 {many, 9}  per child {(many - few) / 90.0, 7:F1} B; fixed {few - 10 * (many - few) / 90.0, 7:F0} B"
        );
    }

    private static void PrintPhases(int owners, int children)
    {
        var phases = ReadPhaseProbe.Measure(owners, children);
        var rows = owners * children;

        Line(
            $"== phases over {owners} owners x {children} children = {rows} rows (total bytes, then per row)"
        );

        Row("driver: every column of every row, kept nowhere", phases.Driver, rows);
        Row("materialize: hydrate + snapshot + entry table (no staging)", phases.Materialize, rows);
        Row("stage into one set, nothing published", phases.StageOnly, rows);
        Row("stage + publish, one call of all the owners (fetch)", phases.StageAndPublishAll, rows);
        Row(
            "stage + publish, calls of 25 owners (batched lazy)",
            phases.StageAndPublishBatches,
            rows
        );
        Row("stage + group by owner (GroupedEntityList), nothing published", phases.Grouped, rows);
        Row("copy of each list without the deleted (WithoutRemoved)", phases.WithoutRemoved, rows);
        Row("fill the bags (snapshot + the bag's own list)", phases.BagFill, rows);
        Line(
            $"  owners: driver {phases.DriverOwners, 8} B, stage + publish {phases.StageAndPublishOwners, 8} B  = {phases.DriverOwners / (double)owners, 7:F1} / {phases.StageAndPublishOwners / (double)owners, 7:F1} B per owner"
        );
    }

    private static void PrintHandWritten()
    {
        Line("== hand-written control over the same rows (records, one dictionary), total bytes");

        foreach (var owners in new[] { 10, 100 })
        {
            foreach (var children in new[] { 10, 100 })
            {
                var bytes = HandWrittenRead.Measure(owners, children);

                Line(
                    $"  M={owners, 3} N={children, 3}  {bytes, 9}  ({bytes / (double)(owners * children), 7:F1} B/child)"
                );
            }
        }
    }

    private static void Row(string phase, long bytes, int rows) =>
        Line($"  {phase, -66} {bytes, 10}  {bytes / (double)rows, 8:F1} B/row");

    private static void Line(string text) =>
        Console.Error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{text}"));
}
