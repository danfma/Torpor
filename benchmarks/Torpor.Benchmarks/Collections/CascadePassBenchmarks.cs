using System;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Sessions;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Collections;

namespace Torpor.Benchmarks.Collections;

/// <summary>
/// The cascade pass a flush runs first when the session tracks a type that owns collections
/// (ADR-0009, Decision 5; benchmark note 0005), with N loaded, unchanged orders whose lines were
/// never read: <see cref="CascadePass"/> is the pass alone, over the session's own trackers;
/// <see cref="Flush"/> is the whole flush of the same session (the pass, then the dirty check of
/// every order, which finds nothing to write), so the two show the pass's share. No row is sent.
/// </summary>
[MemoryDiagnoser]
public class CascadePassBenchmarks
{
    private NpgsqlDataSource _dataSource = null!;
    private ISession _session = null!;
    private CollectionCascadePass _pass = null!;
    private ISessionTransaction _transaction = null!;

    [Params(1, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void LoadOrders()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        _session = SessionFactory
            .Create(NpgsqlProvider.Create(_dataSource), OrderingMappings.AddTo)
            .OpenSession();

        foreach (var id in SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count))
        {
            _ = _session.Get<Order, OrderId>(id);
        }

        // A separate pass over the same trackers, built like the session's own.
        _pass = new CollectionCascadePass(SessionInternals.TrackersOf(_session));
    }

    [GlobalCleanup]
    public void Close()
    {
        _session.Dispose();
        _dataSource.Dispose();
    }

    [IterationSetup(Target = nameof(FlushWithChanges))]
    public void PrepareCollectionChange()
    {
        Close();
        LoadOrders();

        _transaction = _session.BeginTransaction();

        var order = _session.Get<Order, OrderId>(SeedOrders.IdAt(SeedOrders.FirstChildlessRow))
            ?? throw new InvalidOperationException("The seeded childless order is missing.");

        ((PersistentBag<OrderLine>)order.Lines).FillLoaded([]);
        order.AddLine(new OrderLine(Guid.NewGuid(), "collection flush benchmark", 1));
    }

    [IterationCleanup(Target = nameof(FlushWithChanges))]
    public void RollBackCollectionChange()
    {
        _transaction.Rollback();
        _transaction.Dispose();
    }

    [Benchmark(Baseline = true)]
    public void Flush() => _session.Flush();

    [Benchmark]
    public void FlushWithChanges() => _session.Flush();

    [Benchmark]
    public void CascadePass() => _pass.Run();
}
