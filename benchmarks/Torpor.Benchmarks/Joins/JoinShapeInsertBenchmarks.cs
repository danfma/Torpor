using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Joins;

/// <summary><see cref="JoinInsertBenchmarks"/> by hand on the other shapes.</summary>
[MemoryDiagnoser]
[SimpleJob(warmupCount: 10, iterationCount: 40)]
public class JoinShapeInsertBenchmarks : JoinBenchmarks
{
    [Params(JoinKeyShape.GuidKeys, JoinKeyShape.ManyOwners, JoinKeyShape.Tenant)]
    public JoinKeyShape Shape { get; set; }

    [Params(10, 100)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Prepare() => Open(Shape, Rows);

    [IterationSetup]
    public void Empty() => Restore([]);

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
