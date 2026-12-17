using System;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using NHibernate;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Contenders.Hibernate;
using Torpor.Benchmarks.Database;
using HibernateOrder = NHibernate.Criterion.Order;
using HibernateRestrictions = NHibernate.Criterion.Restrictions;
using Order = Ordering.Domain.Orders.Order;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// A criteria listing of N orders four ways, each in a fresh session (ADR-0032, Decision 10): tracked
/// (the baseline), read-only (<c>SetReadOnly(true)</c>: identity and lazy loading, no snapshot), a DTO
/// projection of the same rows (no identity, nothing tracked) and NHibernate's read-only criteria.
/// Each reads the 1,000 childless orders from <see cref="SeedOrders.FirstChildlessRow"/> on, so the
/// rows are the same. Run with <c>--filter *ReadOnlyList*</c>; the controls are
/// <c>*LoadManyById*</c>, <c>*SqlEntityQuery*</c> and <c>*ChildrenOfMany*</c>.
/// </summary>
[MemoryDiagnoser]
public class ReadOnlyListBenchmarks : IDisposable
{
    private TorporOrderListings _listings = null!;
    private ISessionFactory _hibernate = null!;
    private OrderId[] _ids = [];
    private Guid[] _keys = [];

    [Params(10, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup(Targets = [nameof(Tracked), nameof(ReadOnly), nameof(Dto)])]
    public void OpenTorpor()
    {
        PrepareArguments();

        _listings = new TorporOrderListings(BenchmarkDatabase.ConnectionString);
    }

    [GlobalSetup(Target = nameof(NHibernate))]
    public void OpenNHibernate()
    {
        PrepareArguments();

        _hibernate = OrderHibernateMapping.BuildSessionFactory(BenchmarkDatabase.ConnectionString);
    }

    [GlobalCleanup]
    public void Dispose()
    {
        _listings?.Dispose();
        _hibernate?.Dispose();
        GC.SuppressFinalize(this);
    }

    [Benchmark(Baseline = true)]
    public async Task<int> Tracked() => (await _listings.ListTrackedAsync(_ids)).Count;

    [Benchmark]
    public async Task<int> ReadOnly() => (await _listings.ListReadOnlyAsync(_ids)).Count;

    [Benchmark]
    public async Task<int> Dto() => (await _listings.ListDtoAsync(_keys)).Count;

    [Benchmark]
    public async Task<int> NHibernate()
    {
        using var session = _hibernate.OpenSession();

        var orders = await session
            .CreateCriteria<Order>()
            .Add(HibernateRestrictions.In("_id", _ids))
            .AddOrder(HibernateOrder.Asc("_id"))
            .SetReadOnly(true)
            .ListAsync<Order>();

        return orders.Count;
    }

    private void PrepareArguments()
    {
        _ids = [.. SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count)];
        _keys = [.. _ids.Select(id => id.Value)];
    }
}
