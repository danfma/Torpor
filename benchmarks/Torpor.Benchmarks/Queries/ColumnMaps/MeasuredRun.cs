using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// One measurement in a process of its own, printed as one CSV line:
/// <c>column-map-cache setup</c>, or <c>column-map-cache &lt;shape&gt; &lt;rows&gt;
/// &lt;hit|full|mix&gt; &lt;off|on&gt;</c>, the last argument being Npgsql's automatic
/// preparation. <c>mix</c> draws the filters of each operation from a fixed sequence; the build
/// decides how many of its texts the cache holds.
/// </summary>
internal static class MeasuredRun
{
    private const int WarmUpOperations = 6_000;
    private const int SettlingOperations = 1_000;
    private const int MeasuredOperations = 20_000;

    public static async Task<int> MainAsync(string[] args)
    {
        var connectionString = BenchmarkDatabase.ConnectionString;

        if (args is ["setup"])
        {
            await MeasuredDatabase.CreateAsync(connectionString);

            return 0;
        }

        var measured = MeasuredCase.Parse(args);
        var line = await RunAsync(connectionString, measured);

        Console.WriteLine(line);

        return 0;
    }

    private static async Task<string> RunAsync(string connectionString, MeasuredCase measured)
    {
        var (shape, rows) = (measured.Shape, measured.Rows);

        var preparation =
            measured.Preparation == Preparation.On
                ? ";Max Auto Prepare=200;Auto Prepare Min Usages=5"
                : "";

        await using var source = NpgsqlDataSource.Create(connectionString + preparation);
        await using var header = await ResultHeader.OpenAsync(source, shape);

        var texts = await TextsAsync(connectionString, shape, rows);
        var factory = SessionFactory.Create(NpgsqlProvider.Create(source), TorporMappings.AddTo);
        var filters = await FiltersAsync(factory, measured);

        await MeasureAsync(factory, measured, filters, 0, WarmUpOperations);
        await Task.Delay(500);
        await MeasureAsync(factory, measured, filters, WarmUpOperations, SettlingOperations);

        var countBefore = shape.CachedTexts(factory);
        var columnMaps = shape.ColumnMapsIn(factory);
        var cachedBefore = CacheState.CachedTexts(columnMaps, texts, header.Reader);
        var first = WarmUpOperations + SettlingOperations;
        var sample = await MeasureAsync(factory, measured, filters, first, MeasuredOperations);
        var cachedAfter = CacheState.CachedTexts(columnMaps, texts, header.Reader);

        var proof = new CacheStateProof(
            countBefore,
            shape.CachedTexts(factory),
            cachedBefore.Count(cached => cached),
            cachedAfter.Count(cached => cached),
            Enumerable
                .Range(first, MeasuredOperations)
                .Count(operation => cachedAfter[filters[operation % filters.Length]])
                / (double)MeasuredOperations
        );

        proof.Require(measured.Side);

        return Line(measured, sample, proof);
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

    /// <summary>Puts the cache in the side's state and gives the filters of its operations.</summary>
    private static async Task<FilterCombination[]> FiltersAsync(
        SessionFactory factory,
        MeasuredCase measured
    )
    {
        switch (measured.Side)
        {
            case CacheSide.Hit:
                await CacheFill.WithMeasuredTextAsync(factory, measured.Shape, measured.Rows);

                return [CacheFill.MeasuredFilters];
            case CacheSide.Full:
                await CacheFill.WithoutMeasuredTextAsync(factory, measured.Shape, measured.Rows);

                return [CacheFill.MeasuredFilters];
            default:
                return FilterSequence.Create();
        }
    }

    private static async Task<OperationSample> MeasureAsync(
        SessionFactory factory,
        MeasuredCase measured,
        FilterCombination[] filters,
        int first,
        int operations
    )
    {
        var ticks = new long[operations];

        GC.Collect();

        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);

        for (var operation = 0; operation < operations; operation++)
        {
            var chosen = filters[(first + operation) % filters.Length];
            var started = Stopwatch.GetTimestamp();
            var read = await measured.Shape.RunAsync(factory, chosen, measured.Rows);

            ticks[operation] = Stopwatch.GetTimestamp() - started;

            if (read != measured.Rows)
            {
                throw new InvalidOperationException(
                    $"Read {read} rows instead of {measured.Rows}."
                );
            }
        }

        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;

        return OperationSample.Of(ticks, allocated);
    }

    private static string Line(
        MeasuredCase measured,
        OperationSample sample,
        CacheStateProof proof
    ) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{measured.Shape.Name},{measured.Rows},{Lower(measured.Side)},{Lower(measured.Preparation)},{sample.MedianMicroseconds:F3},{sample.MeanMicroseconds:F3},{sample.BytesPerOperation:F1},{proof.CountBefore},{proof.CountAfter},{proof.CachedBefore},{proof.CachedAfter},{proof.CachedShare:F4}"
        );

    private static string Lower<TEnum>(TEnum value)
        where TEnum : struct, Enum => Enum.GetName(value)!.ToLowerInvariant();
}
