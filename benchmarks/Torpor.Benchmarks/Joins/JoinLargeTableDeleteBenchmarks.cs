using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// <see cref="JoinDeleteBenchmarks"/> by hand on a join table of about 200,000 rows, where
/// PostgreSQL finds the links of one statement through the primary key instead of reading the whole
/// table. The other rows are loaded once; an iteration only adds the links its operations delete.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 10, iterationCount: 40)]
public class JoinLargeTableDeleteBenchmarks : JoinBenchmarks
{
    private const int OtherOwners = 2_000;

    [Params(100, 1_000)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Prepare()
    {
        Open(JoinKeyShape.LongKeys, Rows);
        Restore([]);

        var first = JoinLayout.Owners;
        var last = first + OtherOwners - 1;

        Storage.Execute(
            $"""
            INSERT INTO join_bench_long_owners SELECT generate_series({first}, {last});
            INSERT INTO join_bench_long_links (owner_id, target_id)
            SELECT o, t FROM generate_series({first}, {last}) AS o
            CROSS JOIN generate_series(0, {JoinLayout.FillerLinks - 1}) AS t;
            """
        );
    }

    [IterationSetup]
    public void Store() => Storage.Add(Sets);

    [Benchmark]
    public async Task Batch()
    {
        foreach (var links in Sets)
        {
            await BatchJoinWrites.DeleteAsync(DataSource, Layout, links);
        }
    }

    [Benchmark]
    public async Task Unnest()
    {
        foreach (var links in Sets)
        {
            await UnnestJoinWrites.DeleteReturningAsync(DataSource, Layout, links);
        }
    }

    [Benchmark]
    public async Task UnnestCounted()
    {
        foreach (var links in Sets)
        {
            await UnnestJoinWrites.DeleteCountedAsync(DataSource, Layout, links);
        }
    }
}
