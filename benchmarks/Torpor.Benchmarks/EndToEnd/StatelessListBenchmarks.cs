using System;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// A criteria listing of N = 1,000 childless orders from
/// <see cref="SeedOrders.FirstChildlessRow"/> four ways, each in a fresh session (ADR-0033):
/// tracked (the baseline), read-only (ADR-0032, identity and lazy loading without snapshot),
/// stateless (no unit of work, detached bags), and a DTO projection (native SQL without entity
/// instances, reading four summary columns with <c>ANY($1)</c> while the entity contenders read all
/// nine mapped columns with <c>IN (...)</c>). Reuses <see cref="TorporOrderListings"/> without
/// adding a second async state machine; the host's <see cref="StatelessListVerification"/> proves
/// all four read the same rows in order. Run with <c>--filter *StatelessList*</c>; the controls are
/// <c>*ReadOnlyList*</c> and <c>*LoadManyById*</c>.
/// </summary>
[MemoryDiagnoser]
public class StatelessListBenchmarks : IDisposable
{
    public const int RowCount = 1_000;

    private TorporOrderListings _listings = null!;
    private OrderId[] _ids = [];
    private Guid[] _keys = [];

    [Params(RowCount)]
    public int Count { get; set; } = RowCount;

    [GlobalSetup]
    public void Open()
    {
        _ids = [.. SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count)];
        _keys = [.. _ids.Select(id => id.Value)];
        _listings = new TorporOrderListings(BenchmarkDatabase.ConnectionString);
    }

    [GlobalCleanup]
    public void Dispose()
    {
        _listings?.Dispose();
        GC.SuppressFinalize(this);
    }

    [Benchmark(Baseline = true)]
    public Task<int> Tracked() => _listings.CountTrackedAsync(_ids);

    [Benchmark]
    public Task<int> ReadOnly() => _listings.CountReadOnlyAsync(_ids);

    [Benchmark]
    public Task<int> Stateless() => _listings.CountStatelessAsync(_ids);

    [Benchmark]
    public Task<int> Dto() => _listings.CountDtoAsync(_keys);
}
