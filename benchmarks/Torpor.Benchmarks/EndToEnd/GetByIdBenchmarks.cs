using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Reads one order by identifier in a fresh session, context or connection per operation, so no
/// identity map answers it: one round trip, hydration and the session's own cost.
/// </summary>
[MemoryDiagnoser]
public class GetByIdBenchmarks : EndToEndBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.ReadRow);

    [Benchmark(Baseline = true)]
    public Task<Order?> Torpor() => Stores.Torpor.FindAsync(Id);

    [Benchmark]
    public Task<Order?> EfCore() => Stores.EfCore.FindAsync(Id);

    [Benchmark]
    public Task<Order?> EfCoreCompiled() => Stores.EfCoreCompiled.FindAsync(Id);

    [Benchmark]
    public Task<Order?> Dapper() => Stores.Dapper.FindAsync(Id);

    [Benchmark]
    public Task<Order?> DapperAot() => Stores.DapperAot.FindAsync(Id);

    [Benchmark]
    public Task<Order?> NHibernate() => Stores.NHibernate.FindAsync(Id);
}
