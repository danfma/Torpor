using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// "N by id": Torpor has no query API yet, so loading N orders is N gets by identifier in one
/// session, and every baseline does the same N single-row reads in one context or connection. It
/// is not a set-based query, and it says nothing about one.
/// </summary>
[MemoryDiagnoser]
public class LoadManyByIdBenchmarks : EndToEndBenchmarks
{
    private IReadOnlyList<OrderId> _ids = [];

    [Params(10)]
    public int Count { get; set; }

    protected override void PrepareArguments() => _ids = SeedOrders.FirstIds(Count);

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.Torpor.FindManyAsync(_ids);

    [Benchmark]
    public Task<int> EfCore() => Stores.EfCore.FindManyAsync(_ids);

    [Benchmark]
    public Task<int> EfCoreCompiled() => Stores.EfCoreCompiled.FindManyAsync(_ids);

    [Benchmark]
    public Task<int> Dapper() => Stores.Dapper.FindManyAsync(_ids);

    [Benchmark]
    public Task<int> DapperAot() => Stores.DapperAot.FindManyAsync(_ids);

    [Benchmark]
    public Task<int> NHibernate() => Stores.NHibernate.FindManyAsync(_ids);
}
