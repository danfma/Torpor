using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Loads one order with tracking and flushes without changing it, in a fresh session or context
/// per operation. The host verified that no library sends an <c>UPDATE</c>. Dapper has no unit of
/// work, so its row is the load alone: the floor for this scenario.
/// </summary>
[MemoryDiagnoser]
public class UnchangedFlushBenchmarks : EndToEndBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.WrittenRow);

    [Benchmark(Baseline = true)]
    public Task Torpor() => Stores.Torpor.LoadUnchangedAsync(Id);

    [Benchmark]
    public Task EfCore() => Stores.EfCore.LoadUnchangedAsync(Id);

    [Benchmark]
    public Task EfCoreCompiled() => Stores.EfCoreCompiled.LoadUnchangedAsync(Id);

    [Benchmark]
    public Task Dapper() => Stores.Dapper.LoadUnchangedAsync(Id);

    [Benchmark]
    public Task DapperAot() => Stores.DapperAot.LoadUnchangedAsync(Id);

    [Benchmark]
    public Task NHibernate() => Stores.NHibernate.LoadUnchangedAsync(Id);
}
