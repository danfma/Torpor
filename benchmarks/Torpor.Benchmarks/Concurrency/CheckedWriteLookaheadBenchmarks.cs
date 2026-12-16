using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Sessions;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;

namespace Torpor.Benchmarks.Concurrency;

/// <summary>
/// The lookahead a flush of several writes runs, outside a transaction, when the session tracks a
/// versioned type (ADR-0010, Decision 3; benchmark note 0006): its worst case, where no write is
/// checked. The session holds N loaded, unchanged orders and two new ones, so the flush's first
/// write is an insert and the lookahead computes the changes of every loaded order before it can
/// answer that no update or delete follows; the flush then computes them again to write.
/// <see cref="FirstWrite"/> finds the first write, as every flush does;
/// <see cref="FirstWriteAndLookahead"/> adds the lookahead, so the difference is its cost. Both put
/// the marked write back, so every operation starts from the same state. No row is sent.
/// </summary>
[MemoryDiagnoser]
public class CheckedWriteLookaheadBenchmarks
{
    private NpgsqlDataSource _dataSource = null!;
    private ISession _session = null!;
    private EntityTrackers _trackers;

    [Params(10, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void TrackOrders()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        _session = SessionFactory
            .Create(NpgsqlProvider.Create(_dataSource), OrderingMappings.AddTo)
            .OpenSession();

        foreach (var id in SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count))
        {
            _ = _session.Get<Order, OrderId>(id);
        }

        foreach (var order in NewOrders.Create(2))
        {
            _session.Add(order);
        }

        _trackers = SessionInternals.TrackersOf(_session);
    }

    [GlobalCleanup]
    public void Close()
    {
        _session.Dispose();
        _dataSource.Dispose();
    }

    [Benchmark(Baseline = true)]
    public bool FirstWrite()
    {
        var writes = _trackers.PendingWrites();
        var first = writes.Next();

        _trackers.RejectWrites();

        return first.Exists;
    }

    /// <summary>
    /// The checked-write question <c>Session.ProfileOf</c> asks when the lookahead can matter; its
    /// <c>HasNext</c>, which stops at the second insert here, is left out.
    /// </summary>
    [Benchmark]
    public bool FirstWriteAndLookahead()
    {
        var writes = _trackers.PendingWrites();
        var first = writes.Next();
        var hasCheckedWrite = first.Kind.ChecksRows() || writes.HasCheckedWrite();

        _trackers.RejectWrites();

        return hasCheckedWrite;
    }
}
