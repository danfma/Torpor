using System;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.UnitOfWork;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;

namespace Torpor.Benchmarks.Tenancy;

/// <summary>
/// The tenant ownership scan (ADR-0013, Decisions 4 and 9; benchmark note 0007), which a flush runs
/// once and every native statement of the autocommit stream runs again: it starts over
/// (<c>BeginFlush</c>) and verifies every live entry of a tenant-owned type. A session opened for a
/// tenant tracks N new entities: <see cref="TenantOwned"/> tracks tenant-owned notes, which are all
/// verified; <see cref="Global"/> tracks global orders, which the scan skips with one check per
/// tracker. CPU only: no row is sent.
/// </summary>
[MemoryDiagnoser]
public class TenantOwnershipScanBenchmarks
{
    private NpgsqlDataSource _dataSource = null!;
    private ISession _tenantOwned = null!;
    private ISession _global = null!;
    private EntityTrackers _tenantOwnedTrackers;
    private EntityTrackers _globalTrackers;

    [Params(10, 100, 1000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void TrackEntities()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(_dataSource),
            catalog =>
            {
                OrderingMappings.AddTo(catalog);
                TorporMappings.AddTo(catalog);
            },
            TenantIsolation.Column
        );

        var tenant = TenantIdentifier.From(Guid.NewGuid());

        _tenantOwned = factory.OpenSession(tenant);
        _global = factory.OpenSession(tenant);

        for (var index = 0; index < Count; index++)
        {
            _tenantOwned.Add(new TenantNote(Guid.NewGuid(), "Benchmark note"));
        }

        foreach (var order in NewOrders.Create(Count))
        {
            _global.Add(order);
        }

        _tenantOwnedTrackers = SessionInternals.TrackersOf(_tenantOwned);
        _globalTrackers = SessionInternals.TrackersOf(_global);
    }

    [GlobalCleanup]
    public void Close()
    {
        _tenantOwned.Dispose();
        _global.Dispose();
        _dataSource.Dispose();
    }

    [Benchmark(Baseline = true)]
    public void TenantOwned()
    {
        _tenantOwnedTrackers.BeginFlush();
        _tenantOwnedTrackers.VerifyOwnership();
    }

    [Benchmark]
    public void Global()
    {
        _globalTrackers.BeginFlush();
        _globalTrackers.VerifyOwnership();
    }
}
