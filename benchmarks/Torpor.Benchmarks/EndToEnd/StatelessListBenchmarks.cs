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
/// instances). Reuses the Torpor contenders of <see cref="ReadOnlyListBenchmarks"/>; the host's
/// <see cref="StatelessListVerification"/> proves all four read the same rows in order.
/// Run with <c>--filter *StatelessList*</c>; the controls are <c>*ReadOnlyList*</c> and
/// <c>*LoadManyById*</c>.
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
    public async Task<int> Tracked() => (await _listings.ListTrackedAsync(_ids)).Count;

    [Benchmark]
    public async Task<int> ReadOnly() => (await _listings.ListReadOnlyAsync(_ids)).Count;

    [Benchmark]
    public async Task<int> Stateless() => (await _listings.ListStatelessAsync(_ids)).Count;

    [Benchmark]
    public async Task<int> Dto() => (await _listings.ListDtoAsync(_keys)).Count;
}
