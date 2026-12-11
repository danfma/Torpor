using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using NHibernate;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Orders.Reading;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Benchmarks.Contenders.Hibernate;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using HibernateOrder = NHibernate.Criterion.Order;
using HibernateRestrictions = NHibernate.Criterion.Restrictions;
using ISession = Torpor.Sessions.ISession;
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
public class ReadOnlyListBenchmarks
{
    /// <summary>One transformer for every session, as an application keeps one.</summary>
    private static readonly ResultTransformer<OrderSummary> Summaries =
        Transformers.AliasToBean<OrderSummary>();

    private NpgsqlDataSource _source = null!;
    private SessionFactory _sessions = null!;
    private ISessionFactory _hibernate = null!;
    private OrderId[] _ids = [];
    private Guid[] _keys = [];

    [Params(10, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void OpenTorpor()
    {
        PrepareArguments();

        _source = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString)
            .EnableArrays()
            .Build();

        _sessions = SessionFactory.Create(NpgsqlProvider.Create(_source), OrderingMappings.AddTo);
    }

    [GlobalSetup(Target = nameof(NHibernate))]
    public void OpenNHibernate()
    {
        PrepareArguments();

        _hibernate = OrderHibernateMapping.BuildSessionFactory(BenchmarkDatabase.ConnectionString);
    }

    [GlobalCleanup]
    public void Close()
    {
        _source?.Dispose();
        _hibernate?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task<int> Tracked()
    {
        await using var session = _sessions.OpenSession();

        return (await Listing(session).ListAsync()).Count;
    }

    [Benchmark]
    public async Task<int> ReadOnly()
    {
        await using var session = _sessions.OpenSession();

        return (await Listing(session).SetReadOnly(true).ListAsync()).Count;
    }

    [Benchmark]
    public async Task<int> Dto()
    {
        await using var session = _sessions.OpenSession();

        var summaries = await session
            .CreateSQLQuery(
                $"SELECT number, status, notes, total_amount FROM orders WHERE id = ANY({_keys}) ORDER BY id"
            )
            .SetResultTransformer(Summaries)
            .ListAsync();

        return summaries.Count;
    }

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

    private ICriteria<Order> Listing(ISession session) =>
        session.Query<Order>().Where(OrderColumns.Id.In(_ids)).OrderBy(OrderColumns.Id);

    private void PrepareArguments()
    {
        _ids = [.. SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count)];
        _keys = [.. _ids.Select(id => id.Value)];
    }
}
