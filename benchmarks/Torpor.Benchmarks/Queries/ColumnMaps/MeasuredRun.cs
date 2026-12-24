using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// One measurement in a process of its own, printed as one CSV line:
/// <c>column-map-cache setup</c>, or <c>column-map-cache &lt;shape&gt; &lt;rows&gt;
/// &lt;hit|full|mix&gt; &lt;prepare: off|on&gt;</c>. <c>mix</c> draws the filters of each
/// operation from a fixed sequence; the build decides how many of its texts the cache holds.
/// </summary>
internal static class MeasuredRun
{
    private const int WarmUpOperations = 6_000;
    private const int MeasuredOperations = 20_000;

    public static async Task<int> MainAsync(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("TORPOR_BENCH_PG")
            ?? throw new InvalidOperationException("TORPOR_BENCH_PG is not set.");

        if (args is ["setup"])
        {
            await MeasuredDatabase.CreateAsync(connectionString);

            return 0;
        }

        var shape = MeasuredShape.Named(args[0]);
        var rows = int.Parse(args[1], CultureInfo.InvariantCulture);
        var side = args[2];
        var prepare = args[3] == "on" ? ";Max Auto Prepare=200;Auto Prepare Min Usages=5" : "";

        await using var source = NpgsqlDataSource.Create(connectionString + prepare);
        await using var header = await MeasuredDatabase.OpenHeaderAsync(source, shape);

        var texts = await TextsAsync(connectionString, shape, rows);
        var factory = SessionFactory.Create(NpgsqlProvider.Create(source), TorporMappings.AddTo);
        var masks = await MasksAsync(factory, shape, rows, side);

        await MeasureAsync(factory, shape, rows, masks, 0, WarmUpOperations);
        await Task.Delay(500);
        await MeasureAsync(factory, shape, rows, masks, WarmUpOperations, WarmUpOperations / 6);

        var countBefore = shape.CachedTexts(factory);
        var columnMaps = shape.ColumnMapsIn(factory);
        var cachedBefore = CacheState.CachedTexts(columnMaps, texts, header);
        var first = WarmUpOperations + (WarmUpOperations / 6);
        var sample = await MeasureAsync(factory, shape, rows, masks, first, MeasuredOperations);
        var cachedAfter = CacheState.CachedTexts(columnMaps, texts, header);

        var cachedShare =
            Enumerable
                .Range(first, MeasuredOperations)
                .Count(operation => cachedAfter[masks[operation % masks.Length]])
            / (double)MeasuredOperations;

        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"{shape.Name},{rows},{side},{args[3]},{sample.MedianMicroseconds:F3},{sample.MeanMicroseconds:F3},{sample.BytesPerOperation:F1},{countBefore},{shape.CachedTexts(factory)},{cachedBefore.Count(cached => cached)},{cachedAfter.Count(cached => cached)},{cachedShare:F4}"
            )
        );

        return 0;
    }

    /// <summary>Traced over a data source of its own, so it prepares nothing for the measured one.</summary>
    private static async Task<IReadOnlyList<string>> TextsAsync(
        string connectionString,
        MeasuredShape shape,
        int rows
    )
    {
        await using var source = NpgsqlDataSource.Create(connectionString);

        return await CommandTexts.OfAsync(source, shape, rows);
    }

    private static async Task<int[]> MasksAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows,
        string side
    )
    {
        switch (side)
        {
            case "hit":
                await CacheFill.WithMeasuredTextAsync(factory, shape, rows);

                return [CacheFill.MeasuredMask];
            case "full":
                await CacheFill.WithoutMeasuredTextAsync(factory, shape, rows);

                return [CacheFill.MeasuredMask];
            case "mix":
                return FilterSequence.Create();
            default:
                throw new ArgumentException($"Unknown side '{side}'.", nameof(side));
        }
    }

    private static async Task<OperationSample> MeasureAsync(
        SessionFactory factory,
        MeasuredShape shape,
        int rows,
        int[] masks,
        int first,
        int operations
    )
    {
        var ticks = new long[operations];

        GC.Collect();

        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);

        for (var operation = 0; operation < operations; operation++)
        {
            var mask = masks[(first + operation) % masks.Length];
            var started = Stopwatch.GetTimestamp();
            var read = await shape.RunAsync(factory, mask, rows);

            ticks[operation] = Stopwatch.GetTimestamp() - started;

            if (read != rows)
            {
                throw new InvalidOperationException($"Read {read} rows instead of {rows}.");
            }
        }

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        return OperationSample.Of(ticks, allocated);
    }
}
