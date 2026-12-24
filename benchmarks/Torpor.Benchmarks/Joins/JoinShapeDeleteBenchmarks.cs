using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Joins;

/// <summary><see cref="JoinDeleteBenchmarks"/> by hand on the other shapes.</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 10, iterationCount: 40)]
public class JoinShapeDeleteBenchmarks : JoinBenchmarks
{
    [Params(JoinKeyShape.GuidKeys, JoinKeyShape.ManyOwners, JoinKeyShape.Tenant)]
    public JoinKeyShape Shape { get; set; }

    [Params(10, 100)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Prepare() => Open(Shape, Rows);

    [IterationSetup]
    public void Store() => Restore(Sets);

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
}
