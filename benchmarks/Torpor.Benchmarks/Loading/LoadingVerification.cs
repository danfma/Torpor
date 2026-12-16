using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Loading;

/// <summary>
/// Runs every loading case of every contender once over data sources that count what they send
/// (<see cref="StatementCounter"/>), checks each result against the value the seed implies, and
/// writes the counts: the round trips and statements the benchmark tables report. Counted, never
/// inferred; the same contenders then run unlogged under BenchmarkDotNet.
/// </summary>
public static class LoadingVerification
{
    private const string OutputFile = "BenchmarkDotNet.Artifacts/loading-counts.md";

    public static async Task RunAsync(string connectionString)
    {
        var counter = new StatementCounter();

        await using var torporSource = new NpgsqlSlimDataSourceBuilder(connectionString)
            .UseLoggerFactory(counter)
            .EnableArrays()
            .Build();

        await using var handSource = new NpgsqlSlimDataSourceBuilder(connectionString)
            .UseLoggerFactory(counter)
            .EnableArrays()
            .Build();

        var torpor = new TorporLoading(
            SessionFactory.Create(NpgsqlProvider.Create(torporSource), OrderingMappings.AddTo)
        );

        var hand = new HandWrittenLoading(handSource);
        var table = new List<Counted>();

        foreach (var children in new[] { 10, 100 })
        {
            await CountChildrenOfOneAsync(torpor, hand, counter, children, table);

            foreach (var parents in new[] { 10, 100 })
            {
                await CountChildrenOfManyAsync(torpor, hand, counter, parents, children, table);
            }
        }

        foreach (var (orders, customers) in new[] { (10, 1), (10, 10), (100, 10), (100, 100) })
        {
            await CountParentsOfManyAsync(torpor, hand, counter, orders, customers, table);
        }

        Write(table);
    }

    private static async Task CountChildrenOfOneAsync(
        TorporLoading torpor,
        HandWrittenLoading hand,
        StatementCounter counter,
        int children,
        List<Counted> table
    )
    {
        var row = LoadingRows.FirstParentRow(children);
        var id = SeedOrders.IdAt(row);
        var expected = LoadingRows.QuantitiesOf(children);
        var name = $"a: Get 1 parent, N={children}";

        await Measure(table, counter, name, "Torpor", expected, () =>
            torpor.ChildrenOfOneAsync(id)
        );

        await Measure(table, counter, name, "TorporFetch", expected, () =>
            torpor.ChildrenOfOneFetchAsync(id)
        );

        await Measure(table, counter, name, "NpgsqlJoin", expected, () =>
            hand.ChildrenOfOneJoinAsync(id.Value)
        );

        await Measure(table, counter, name, "NpgsqlBatch", expected, () =>
            hand.ChildrenOfOneBatchAsync(id.Value)
        );

        await Measure(table, counter, name, "NpgsqlLazy", expected, () =>
            hand.ChildrenOfOneLazyAsync(id.Value)
        );
    }

    private static async Task CountChildrenOfManyAsync(
        TorporLoading torpor,
        HandWrittenLoading hand,
        StatementCounter counter,
        int parents,
        int children,
        List<Counted> table
    )
    {
        var row = LoadingRows.FirstParentRow(children);
        var ids = LoadingRows.Ids(row, parents);
        var guids = LoadingRows.Guids(row, parents);
        var expected = parents * LoadingRows.QuantitiesOf(children);
        var name = $"b: list M={parents} parents, N={children}";

        await Measure(table, counter, name, "Torpor", expected, () =>
            torpor.ChildrenOfManyAsync(ids)
        );

        await Measure(table, counter, name, "TorporFetch", expected, () =>
            torpor.ChildrenOfManyFetchAsync(ids)
        );

        await Measure(table, counter, name, "NpgsqlJoin", expected, () =>
            hand.ChildrenOfManyJoinAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlBatch", expected, () =>
            hand.ChildrenOfManyBatchAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlAny", expected, () =>
            hand.ChildrenOfManyAnyAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlLazy", expected, () =>
            hand.ChildrenOfManyLazyAsync(guids)
        );
    }

    private static async Task CountParentsOfManyAsync(
        TorporLoading torpor,
        HandWrittenLoading hand,
        StatementCounter counter,
        int orders,
        int customers,
        List<Counted> table
    )
    {
        var row = LoadingRows.FirstChildRow(orders, customers);
        var ids = LoadingRows.Ids(row, orders);
        var guids = LoadingRows.Guids(row, orders);
        var expected = orders * LoadingRows.CustomerNameLength;
        var name = $"c: list M={orders} children, K={customers} parents";

        await Measure(table, counter, name, "Torpor", expected, () =>
            torpor.ParentsOfManyAsync(ids)
        );

        await Measure(table, counter, name, "TorporFetch", expected, () =>
            torpor.ParentsOfManyFetchAsync(ids)
        );

        await Measure(table, counter, name, "NpgsqlJoin", expected, () =>
            hand.ParentsOfManyJoinAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlBatch", expected, () =>
            hand.ParentsOfManyBatchAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlAny", expected, () =>
            hand.ParentsOfManyAnyAsync(guids)
        );

        await Measure(table, counter, name, "NpgsqlLazy", expected, () =>
            hand.ParentsOfManyLazyAsync(guids)
        );
    }

    private static async Task Measure(
        List<Counted> table,
        StatementCounter counter,
        string name,
        string contender,
        int expected,
        Func<Task<int>> run
    )
    {
        counter.Reset();

        var actual = await run();

        if (actual != expected)
        {
            throw new InvalidOperationException(
                $"{contender} returned {actual} for [{name}], but the seed implies {expected}."
            );
        }

        table.Add(new Counted(name, contender, counter.RoundTrips, counter.Statements));
    }

    private static void Write(List<Counted> table)
    {
        var text = new StringBuilder();

        text.AppendLine("| Case | Contender | Round trips | Statements |");
        text.AppendLine("|---|---|---:|---:|");

        foreach (var row in table)
        {
            text.AppendLine(
                CultureInfo.InvariantCulture,
                $"| {row.Case} | {row.Contender} | {row.RoundTrips} | {row.Statements} |"
            );
        }

        Directory.CreateDirectory(Path.GetDirectoryName(OutputFile)!);
        File.WriteAllText(OutputFile, text.ToString());
        Console.WriteLine(
            $"// Verified: {table.Count} loading cases return what the seed implies; counts in {OutputFile}"
        );
        Console.WriteLine(text);
    }

    private sealed record Counted(string Case, string Contender, int RoundTrips, int Statements);
}
