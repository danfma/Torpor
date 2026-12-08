using System;
using System.Globalization;
using System.Threading.Tasks;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// Prints the attribution table of benchmark note 0014. Not part of the suite (it asserts nothing):
/// run it with <c>dotnet test --project tests/Torpor.Tests -c Release -f net10.0 --treenode-filter
/// "/*/*/WriteAllocationReport/*" -- --report-trx</c>, or read the output of the explicit test.
/// </summary>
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
        var one = WriteAllocationProbe.Measure(shape, 1, modified);
        var ten = WriteAllocationProbe.Measure(shape, 10, modified);
        var hundred = WriteAllocationProbe.Measure(shape, 100, modified);

        Console.Error.WriteLine(
            $"== {shape.Name}, {(modified ? "update" : "insert")}: total bytes at N = 1 / 10 / 100, then per entity ((N100 - N10) / 90)"
        );

        Row("Add (tracking)", one.Add, ten.Add, hundred.Add);
        Row("Cascade pass + BeginFlush", one.Cascade, ten.Cascade, hundred.Cascade);
        Row("Plan (cursor, PendingWrite, dirty check)", one.Plan, ten.Plan, hundred.Plan);
        Row("Bind (PrepareWrite)", one.Bind, ten.Bind, hundred.Bind);
        Row(
            "Assembly (batch, checks, execute; driver excluded)",
            one.Assembly,
            ten.Assembly,
            hundred.Assembly
        );
        Row("Driver (scripted batch command)", one.Driver, ten.Driver, hundred.Driver);
        Row("Bind into real Npgsql commands", one.BindNpgsql, ten.BindNpgsql, hundred.BindNpgsql);
        Row(
            "  of which Npgsql's empty command objects",
            one.NpgsqlFloor,
            ten.NpgsqlFloor,
            hundred.NpgsqlFloor
        );
        Row("-- write step", one.Write, ten.Write, hundred.Write);
        Row("Accept", one.Accept, ten.Accept, hundred.Accept);
        Row("Tail (guards, implicit transaction)", one.Tail, ten.Tail, hundred.Tail);
        Row("-- Flush", one.Flush, ten.Flush, hundred.Flush);
    }

    private static void Row(string phase, long one, long ten, long hundred) =>
        Console.Error.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"  {phase, -58} {one, 9} {ten, 9} {hundred, 9}   {(hundred - ten) / 90.0, 9:F1} B/entity"
            )
        );
}
