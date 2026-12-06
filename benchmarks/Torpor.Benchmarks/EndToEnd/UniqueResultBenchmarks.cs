using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Reads the <c>version</c> of one order as a scalar through each library's raw SQL, in a fresh
/// session, context or connection per operation. Each sends
/// <c>SELECT version FROM orders WHERE id = $1</c> with the identifier as a parameter; EF Core
/// wraps it in a subquery with <c>LIMIT 2</c> because it composes <c>SingleAsync</c> over it. The
/// host verified that every library returns the seeded version.
/// </summary>
[MemoryDiagnoser]
public class UniqueResultBenchmarks : EndToEndBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.ReadRow);

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.Torpor.VersionAsync(Id);

    [Benchmark]
    public Task<int> EfCore() => Stores.EfCore.VersionAsync(Id);

    [Benchmark]
    public Task<int> Dapper() => Stores.Dapper.VersionAsync(Id);

    [Benchmark]
    public Task<int> DapperAot() => Stores.DapperAot.VersionAsync(Id);

    [Benchmark]
    public Task<int> NHibernate() => Stores.NHibernate.VersionAsync(Id);
}
