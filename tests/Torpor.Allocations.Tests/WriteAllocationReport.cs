using System;
using System.Globalization;
using System.Threading.Tasks;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Prints the attribution table of benchmark note 0014, phase by phase. Not part of the gate: it
/// asserts nothing, and it reaches into the session's private steps, so a rename breaks it and not
/// the pinned tests. Run it when a pin fails for a legitimate reason, to see which phase moved:
/// <c>dotnet test --project tests/Torpor.Allocations.Tests -c Release -f net10.0 --treenode-filter
/// "/*/*/WriteAllocationReport/*" -- --output Detailed</c> (the table goes to the error stream).
/// </summary>
[NotInParallel]
public sealed class WriteAllocationReport
{
    [Test]
    [Explicit]
    public Task PrintTheAttributionTable()
    {
        foreach (var shape in new[] { WriteShape.Orders, WriteShape.Tags })
        {
            foreach (var modified in new[] { false, true })
            {
                Print(shape, modified);
            }
        }

        return Task.CompletedTask;
    }

    private static void Print(WriteShape shape, bool modified)
    {
        var one = PhaseProbe.Measure(shape, 1, modified);
        var ten = PhaseProbe.Measure(shape, 10, modified);
        var hundred = PhaseProbe.Measure(shape, 100, modified);
        var kind = modified ? "update" : "insert";

        Console.Error.WriteLine(
            $"== {shape.Name}, {kind}: total bytes at N = 1 / 10 / 100, then per entity ((N100 - N10) / 90)"
        );

        void Row(string phase, Func<FlushAllocation, long> bytes) =>
            Console.Error.WriteLine(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {phase, -58} {bytes(one), 9} {bytes(ten), 9} {bytes(hundred), 9}   {(bytes(hundred) - bytes(ten)) / 90.0, 9:F1} B/entity"
                )
            );

        Row("Add (tracking)", static a => a.Add);
        Row("Cascade pass + BeginFlush", static a => a.Cascade);
        Row("Plan (cursor, PendingWrite, dirty check)", static a => a.Plan);
        Row("Bind (PrepareWrite)", static a => a.Bind);
        Row("Assembly (batch, checks, execute; driver excluded)", static a => a.Assembly);
        Row("Driver (scripted batch command)", static a => a.Driver);
        Row("Bind into real Npgsql commands", static a => a.BindNpgsql);
        Row("  of which Npgsql's empty command objects", static a => a.NpgsqlFloor);
        Row("-- write step", static a => a.Write);
        Row("Accept", static a => a.Accept);
        Row("Tail (guards, implicit transaction)", static a => a.Tail);
        Row("-- Flush", static a => a.Flush);
    }
}
