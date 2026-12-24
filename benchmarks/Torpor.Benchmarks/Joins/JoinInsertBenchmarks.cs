using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Joins;

/// <summary>Links added to one owner: a Torpor flush, the same batch by hand, one statement.</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 10, iterationCount: 40)]
public class JoinInsertBenchmarks : JoinBenchmarks
{
    private TorporJoinWrites? _torpor;

    [Params(1, 2, 5, 10, 100, 1_000)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Prepare() => Open(JoinKeyShape.LongKeys, Rows);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _torpor?.Close();
        }

        base.Dispose(disposing);
    }

    [IterationSetup(Targets = [nameof(Batch), nameof(Unnest)])]
    public void Empty() => Restore([]);

    [IterationSetup(Target = nameof(Torpor))]
    public void EmptyAndChangeCollections()
    {
        Restore([]);
        _torpor ??= new TorporJoinWrites(DataSource);
        _torpor.PrepareInserts(Sets);
    }

    [IterationCleanup(Target = nameof(Torpor))]
    public void CloseSessions() => _torpor!.Close();

    [Benchmark(OperationsPerInvoke = LinkSets.Operations)]
    public Task Torpor() => _torpor!.FlushAsync();

    [Benchmark(OperationsPerInvoke = LinkSets.Operations)]
    public async Task Batch()
    {
        foreach (var links in Sets)
        {
            await BatchJoinWrites.InsertAsync(DataSource, Layout, links);
        }
    }

    [Benchmark(OperationsPerInvoke = LinkSets.Operations)]
    public async Task Unnest()
    {
        foreach (var links in Sets)
        {
            await UnnestJoinWrites.InsertAsync(DataSource, Layout, links);
        }
    }
}
