using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Adds N new orders in a fresh session or context and writes them with one flush. Torpor sends one
/// atomic batch; <see cref="TorporPerCommand"/>, the control in the same run, sends Torpor's
/// previous flush (<c>BEGIN</c>, one <c>INSERT</c> per order, <c>COMMIT</c>); EF Core compiled
/// batches as it always does. The host verified that each inserts exactly N rows.
/// </summary>
/// <remarks>
/// The inserted rows are deleted after every iteration, outside the measurement, so the table stays
/// near the seed. That needs a fixed invocation count per iteration (BenchmarkDotNet would
/// otherwise run one invocation per iteration); with 32, the longest iteration (the per-command
/// control at N = 100) took about one second when measured.
/// </remarks>
[MemoryDiagnoser]
[InvocationCount(32)]
public class InsertManyBenchmarks : EndToEndBenchmarks
{
    [Params(10, 100)]
    public int Count { get; set; }

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.Torpor.InsertNewAsync(Count);

    [Benchmark]
    public Task TorporPerCommand() => Stores.TorporPerCommand.InsertNewAsync(Count);

    [Benchmark]
    public Task EfCoreCompiled() => Stores.EfCoreCompiled.InsertNewAsync(Count);

    [IterationCleanup]
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "BenchmarkDotNet calls its iteration hooks on the benchmark instance."
    )]
    public void DeleteInsertedOrders() =>
        BenchmarkDatabase.DeleteInsertedOrders(BenchmarkDatabase.ConnectionString);
}
