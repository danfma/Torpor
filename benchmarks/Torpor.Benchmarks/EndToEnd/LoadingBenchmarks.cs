using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Loading;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Opens the hand-written Npgsql contenders of the parent-and-children benchmarks; Torpor's own
/// setup is the one every end-to-end class shares. Dapper and EF Core are not contenders here: the
/// suite's baselines map no collection and no association, so there is nothing to <c>Include</c>.
/// </summary>
public abstract class LoadingBenchmarks : EndToEndBenchmarks
{
    [GlobalSetup(Targets = ["NpgsqlJoin", "NpgsqlBatch", "NpgsqlAny", "NpgsqlLazy"])]
    public void OpenNpgsql() => Open(stores => stores.OpenNpgsql());
}

/// <summary>(a) Get one parent, then enumerate its N children.</summary>
[MemoryDiagnoser]
public class ChildrenOfOneBenchmarks : LoadingBenchmarks
{
    private Guid _guid;
    private OrderId _id;

    [Params(10, 100)]
    public int Children { get; set; }

    protected override void PrepareArguments()
    {
        var row = LoadingRows.FirstParentRow(Children);

        _guid = SeedOrders.IdAt(row).Value;
        _id = SeedOrders.IdAt(row);
    }

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.TorporLoading.ChildrenOfOneAsync(_id);

    [Benchmark]
    public Task<int> TorporFetch() => Stores.TorporLoading.ChildrenOfOneFetchAsync(_id);

    [Benchmark]
    public Task<int> NpgsqlJoin() => Stores.Npgsql.ChildrenOfOneJoinAsync(_guid);

    [Benchmark]
    public Task<int> NpgsqlBatch() => Stores.Npgsql.ChildrenOfOneBatchAsync(_guid);

    [Benchmark]
    public Task<int> NpgsqlLazy() => Stores.Npgsql.ChildrenOfOneLazyAsync(_guid);
}

/// <summary>(b) List M parents by a criteria, then enumerate each one's N children (the N+1).</summary>
[MemoryDiagnoser]
public class ChildrenOfManyBenchmarks : LoadingBenchmarks
{
    private Guid[] _guids = [];
    private OrderId[] _ids = [];

    [Params(10, 100)]
    public int Parents { get; set; }

    [Params(10, 100)]
    public int Children { get; set; }

    protected override void PrepareArguments()
    {
        var row = LoadingRows.FirstParentRow(Children);

        _guids = LoadingRows.Guids(row, Parents);
        _ids = LoadingRows.Ids(row, Parents);
    }

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.TorporLoading.ChildrenOfManyAsync(_ids);

    [Benchmark]
    public Task<int> TorporFetch() => Stores.TorporLoading.ChildrenOfManyFetchAsync(_ids);

    [Benchmark]
    public Task<int> NpgsqlJoin() => Stores.Npgsql.ChildrenOfManyJoinAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlBatch() => Stores.Npgsql.ChildrenOfManyBatchAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlAny() => Stores.Npgsql.ChildrenOfManyAnyAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlLazy() => Stores.Npgsql.ChildrenOfManyLazyAsync(_guids);
}

/// <summary>(c) List M children, then read each one's many-to-one parent, K distinct.</summary>
[MemoryDiagnoser]
public class ParentsOfManyBenchmarks : LoadingBenchmarks
{
    private Guid[] _guids = [];
    private OrderId[] _ids = [];

    /// <summary>
    /// The orders listed (M) and the distinct customers they point to (K): "M10K1", "M10K10",
    /// "M100K10", "M100K100". A string: a parameter type of this namespace would hide the
    /// <c>Torpor</c> namespace behind the benchmark method of that name in BenchmarkDotNet's
    /// generated code.
    /// </summary>
    [Params("M10K1", "M10K10", "M100K10", "M100K100")]
    public string Shape { get; set; } = "";

    protected override void PrepareArguments()
    {
        var (orders, customers) = LoadingRows.ParseShape(Shape);
        var row = LoadingRows.FirstChildRow(orders, customers);

        _guids = LoadingRows.Guids(row, orders);
        _ids = LoadingRows.Ids(row, orders);
    }

    [Benchmark(Baseline = true)]
    public Task<int> Torpor() => Stores.TorporLoading.ParentsOfManyAsync(_ids);

    [Benchmark]
    public Task<int> TorporFetch() => Stores.TorporLoading.ParentsOfManyFetchAsync(_ids);

    [Benchmark]
    public Task<int> NpgsqlJoin() => Stores.Npgsql.ParentsOfManyJoinAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlBatch() => Stores.Npgsql.ParentsOfManyBatchAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlAny() => Stores.Npgsql.ParentsOfManyAnyAsync(_guids);

    [Benchmark]
    public Task<int> NpgsqlLazy() => Stores.Npgsql.ParentsOfManyLazyAsync(_guids);
}
