using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// Links removed from one owner, each delete checked: a Torpor flush, the same batch by hand, one
/// statement returning positions (<see cref="Unnest"/>) and one compared by its count.
/// </summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 10, iterationCount: 40)]
public class JoinDeleteBenchmarks : JoinBenchmarks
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

    [IterationSetup(Targets = [nameof(Batch), nameof(Unnest), nameof(UnnestCounted)])]
    public void Store() => Restore(Sets);

    [IterationSetup(Target = nameof(Torpor))]
    public void StoreAndChangeCollections()
    {
        Restore(Sets);
        _torpor ??= new TorporJoinWrites(DataSource);
        _torpor.PrepareDeletes(Sets);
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
            await BatchJoinWrites.DeleteAsync(DataSource, Layout, links);
        }
    }

    [Benchmark(OperationsPerInvoke = LinkSets.Operations)]
    public async Task Unnest()
    {
        foreach (var links in Sets)
        {
            await UnnestJoinWrites.DeleteReturningAsync(DataSource, Layout, links);
        }
    }

    [Benchmark(OperationsPerInvoke = LinkSets.Operations)]
    public async Task UnnestCounted()
    {
        foreach (var links in Sets)
        {
            await UnnestJoinWrites.DeleteCountedAsync(DataSource, Layout, links);
        }
    }
}
