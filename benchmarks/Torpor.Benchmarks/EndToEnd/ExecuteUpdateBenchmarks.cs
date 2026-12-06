using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Runs a native <c>UPDATE orders SET notes = $1 WHERE id = $2</c> through each library's raw SQL
/// and returns the rows affected, in a fresh session, context or connection per operation and
/// without an explicit transaction. Every run stores the same notes. The host verified that each
/// library affects one row and stores them.
/// </summary>
[MemoryDiagnoser]
public class ExecuteUpdateBenchmarks : EndToEndBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.WrittenRow);

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.Torpor.StampNotesAsync(Id);

    [Benchmark]
    public Task<int> EfCore() => Stores.EfCore.StampNotesAsync(Id);

    [Benchmark]
    public Task<int> Dapper() => Stores.Dapper.StampNotesAsync(Id);

    [Benchmark]
    public Task<int> DapperAot() => Stores.DapperAot.StampNotesAsync(Id);

    [Benchmark]
    public Task<int> NHibernate() => Stores.NHibernate.StampNotesAsync(Id);
}
