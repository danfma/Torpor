using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using NHibernate;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.EntityFrameworkCore;
using Ordering.EntityFrameworkCore.RuntimeBuiltModel;
using Ordering.Persistence;
using Torpor.Benchmarks.Contenders.Hibernate;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;
using HibernateSession = NHibernate.ISession;
using TorporSession = Torpor.Sessions.ISession;

namespace Torpor.Benchmarks.UnitOfWork;

/// <summary>
/// One long-lived session per unit-of-work library, each tracking the same loaded order, so the
/// benchmarks measure what happens in memory once the row is there: no round trip. Each library is
/// opened only for its own benchmarks (target-specific setup), so the Torpor benchmarks also run as
/// Native AOT, where EF Core and NHibernate cannot.
/// </summary>
public abstract class TrackedOrderBenchmarks
{
    protected static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.ReadRow);

    private NpgsqlDataSource? _torporSource;
    private NpgsqlDataSource? _efCoreSource;
    private ISessionFactory? _hibernateFactory;

    protected TorporSession Torpor { get; private set; } = null!;

    protected OrderingContext EfCore { get; private set; } = null!;

    protected HibernateSession Hibernate { get; private set; } = null!;

    [GlobalCleanup]
    public void Close()
    {
        // Each property stays null when its library was not opened for this benchmark.
        Hibernate?.Dispose();
        _hibernateFactory?.Dispose();
        EfCore?.Dispose();
        Torpor?.Dispose();
        _efCoreSource?.Dispose();
        _torporSource?.Dispose();
    }

    protected void OpenTorpor()
    {
        _torporSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        Torpor = SessionFactory
            .Create(NpgsqlProvider.Create(_torporSource), OrderingMappings.AddTo)
            .OpenSession();

        _ = Torpor.Get<Order, OrderId>(Id) ?? throw Missing("Torpor");
    }

    protected void OpenEfCore()
    {
        _efCoreSource = NpgsqlDataSource.Create(BenchmarkDatabase.ConnectionString);
        EfCore = new OrderingContext(OrderingContextOptions.For<OrderingContext>(_efCoreSource));

        _ = EfCore.Orders.Single(order => order.Id == Id);
    }

    protected void OpenHibernate()
    {
        _hibernateFactory = OrderHibernateMapping.BuildSessionFactory(
            BenchmarkDatabase.ConnectionString
        );

        Hibernate = _hibernateFactory.OpenSession();

        _ = Hibernate.Get<Order>(Id) ?? throw Missing("NHibernate");
    }

    private static InvalidOperationException Missing(string library) =>
        new($"{library} did not find order {Id.Value}.");
}
