using System;
using System.Diagnostics;
using System.Linq;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>The latency and allocation per operation of one measured loop.</summary>
internal readonly record struct OperationSample(
    double MedianMicroseconds,
    double MeanMicroseconds,
    double BytesPerOperation
)
{
    public static OperationSample Of(long[] ticks, long allocatedBytes)
    {
        var sorted = ticks.Order().ToArray();
        var median = (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2.0;

        return new OperationSample(
            Microseconds(median),
            Microseconds(sorted.Average()),
            allocatedBytes / (double)sorted.Length
        );
    }

    private static double Microseconds(double ticks) => ticks * 1_000_000 / Stopwatch.Frequency;
}
