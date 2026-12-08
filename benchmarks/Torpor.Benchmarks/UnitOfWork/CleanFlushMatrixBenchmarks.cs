using System;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.UnitOfWork;

/// <summary>
/// The flush of a session with nothing to write (benchmark note 0013), what every auto-flush before
/// a query pays: N loaded, unchanged entities of one type, no command and no connection. Each
/// benchmark tracks a different shape, so the cost of each step shows apart:
/// <see cref="Orders"/> (versioned, owns a collection, so the cascade pass runs),
/// <see cref="Customers"/> (a database-generated version, no collection) and
/// <see cref="Lines"/> (no version, no collection, a many-to-one). No sample entity is
/// tenant-scoped, so the tenant ownership scan is not measured here (note 0009 measured it apart).
/// </summary>
[MemoryDiagnoser]
public class CleanFlushMatrixBenchmarks
{
    private NpgsqlDataSource _dataSource = null!;
    private ISession _session = null!;

    [Params(1, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup(Target = nameof(Orders))]
    public void LoadOrders()
    {
        Open();

        foreach (var id in SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count))
        {
            _ = _session.Get<Order, OrderId>(id) ?? throw Missing(id);
        }
    }

    [GlobalSetup(Target = nameof(Customers))]
    public void LoadCustomers()
    {
        Open();

        for (var number = 1; number <= Count; number++)
        {
            var id = SeedChildren.CustomerIdAt(number);

            _ = _session.Get<Customer, CustomerId>(id) ?? throw Missing(id);
        }
    }

    [GlobalSetup(Target = nameof(Lines))]
    public void LoadLines()
    {
        Open();

        for (var index = 0; index < Count; index++)
        {
            var row = (index / SeedChildren.SmallLines) + 1;
            var id = SeedChildren.LineIdAt(row, (index % SeedChildren.SmallLines) + 1);

            _ = _session.Get<OrderLine, Guid>(id) ?? throw Missing(id);
        }
    }

    [GlobalCleanup]
    public void Close()
    {
        _session.Dispose();
        _dataSource.Dispose();
    }

    [Benchmark(Baseline = true)]
    public void Orders() => _session.Flush();

    [Benchmark]
    public void Customers() => _session.Flush();

    [Benchmark]
    public void Lines() => _session.Flush();

    private void Open()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        _session = SessionFactory
            .Create(NpgsqlProvider.Create(_dataSource), OrderingMappings.AddTo)
            .OpenSession();
    }

    private static InvalidOperationException Missing(object id) =>
        new($"The seeded row {id} is missing: is the benchmark database seeded?");
}
