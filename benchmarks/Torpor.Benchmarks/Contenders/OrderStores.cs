using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ordering.Dapper.Orders;
using Ordering.EntityFrameworkCore;
using Ordering.EntityFrameworkCore.CompiledModel;
using Ordering.EntityFrameworkCore.RuntimeBuiltModel;
using Ordering.Persistence;
using Torpor.Benchmarks.Contenders.Hibernate;
using Torpor.Benchmarks.Loading;
using Torpor.Benchmarks.Tags;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sql.Providers;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// The stores of the libraries opened so far, each over its own connection pool and set up as its
/// documentation recommends: Torpor over a slim Npgsql data source (plus a control that sends one
/// command per write instead of one batch), EF Core with pooled contexts,
/// Dapper over a pooled data source, NHibernate with its own Npgsql connections. A benchmark opens
/// only the library it measures, so the Native AOT runs never touch the reflection-based ones; the
/// host's verification opens all of them. The properties of libraries not opened stay null.
/// </summary>
public sealed class OrderStores : IDisposable
{
    private readonly string _connectionString;
    private readonly Stack<IDisposable> _resources = new();

    public OrderStores(string connectionString) => _connectionString = connectionString;

    public TorporOrderStore Torpor { get; private set; } = null!;

    /// <summary>Gets the stateless-write operations over the same session factory as <see cref="Torpor"/>.</summary>
    public TorporOrderWrites TorporWrites { get; private set; } = null!;

    /// <summary>Gets the unversioned write operations over the same session factory as <see cref="Torpor"/>.</summary>
    public TorporTagStore TorporTags { get; private set; } = null!;

    /// <summary>Gets the unversioned write operations over the same session factory as <see cref="TorporPerCommand"/>.</summary>
    public TorporTagStore TorporPerCommandTags { get; private set; } = null!;

    /// <summary>Gets the hand-written Npgsql unversioned writes (the control of their rows).</summary>
    public HandWrittenTagStore HandWrittenTags { get; private set; } = null!;

    /// <summary>Gets the parent-and-children operations over the same session factory as <see cref="Torpor"/>.</summary>
    public TorporLoading TorporLoading { get; private set; } = null!;

    /// <summary>Gets the hand-written Npgsql loads of a parent with its children (no library).</summary>
    public HandWrittenLoading Npgsql { get; private set; } = null!;

    /// <summary>
    /// Gets Torpor with <see cref="WriteBatching.None"/>: the flush path before batching.
    /// </summary>
    public TorporOrderStore TorporPerCommand { get; private set; } = null!;

    public EfCoreOrderStore EfCore { get; private set; } = null!;

    public CompiledOrderStore EfCoreCompiled { get; private set; } = null!;

    public DapperOrderStore Dapper { get; private set; } = null!;

    public DapperAotOrderStore DapperAot { get; private set; } = null!;

    public NHibernateOrderStore NHibernate { get; private set; } = null!;

    /// <summary>Gets NHibernate's stateless writes without a batch size, over a session factory of their own.</summary>
    public NHibernateOrderWrites NHibernateStateless { get; private set; } = null!;

    /// <summary>Gets NHibernate's stateless writes with a batch size, over a session factory of their own.</summary>
    public NHibernateOrderWrites NHibernateStatelessBatched { get; private set; } = null!;

    public void OpenTorpor(ILoggerFactory? loggerFactory = null) =>
        Torpor = Own(TorporDataSource(loggerFactory), source =>
        {
            var sessions = SessionFactory.Create(
                NpgsqlProvider.Create(source),
                OrderingMappings.AddTo
            );

            TorporLoading = new TorporLoading(sessions);
            TorporWrites = new TorporOrderWrites(sessions, source);

            // Its own factory: a catalog with one more entity would add a tracker slot to every
            // session of the order rows, which earlier notes measured without it.
            TorporTags = TagStoreOver(NpgsqlProvider.Create(source));

            return new TorporOrderStore(sessions);
        });

    public void OpenNpgsql() =>
        Npgsql = Own(
            new NpgsqlSlimDataSourceBuilder(_connectionString).EnableArrays().Build(),
            source => new HandWrittenLoading(source)
        );

    public void OpenTorporPerCommand() =>
        TorporPerCommand = Own(new NpgsqlSlimDataSourceBuilder(_connectionString).Build(), source =>
        {
            var sessions = SessionFactory.Create(
                NpgsqlProvider.Create(source) with
                {
                    WriteBatching = WriteBatching.None,
                },
                OrderingMappings.AddTo
            );

            TorporPerCommandTags = TagStoreOver(
                NpgsqlProvider.Create(source) with
                {
                    WriteBatching = WriteBatching.None,
                }
            );

            return new TorporOrderStore(sessions);
        });

    public void OpenHandWrittenTags() =>
        HandWrittenTags = Own(
            NpgsqlDataSource.Create(_connectionString),
            source => new HandWrittenTagStore(source)
        );

    public void OpenEfCore() =>
        EfCore = Own(NpgsqlDataSource.Create(_connectionString), source => new EfCoreOrderStore(
            new PooledDbContextFactory<OrderingContext>(
                OrderingContextOptions.For<OrderingContext>(source)
            )
        ));

    public void OpenEfCoreCompiled() =>
        EfCoreCompiled = Own(
            NpgsqlDataSource.Create(_connectionString),
            source => new CompiledOrderStore(
                new PooledDbContextFactory<CompiledOrderingContext>(
                    OrderingContextOptions.For<CompiledOrderingContext>(source)
                )
            )
        );

    public void OpenDapper() =>
        Dapper = Own(NpgsqlDataSource.Create(_connectionString), source => new DapperOrderStore(
            source
        ));

    public void OpenDapperAot() =>
        DapperAot = Own(
            NpgsqlDataSource.Create(_connectionString),
            source => new DapperAotOrderStore(source)
        );

    public void OpenNHibernate() =>
        NHibernate = Own(
            OrderHibernateMapping.BuildSessionFactory(_connectionString),
            factory => new NHibernateOrderStore(factory)
        );

    public void OpenNHibernateStateless(bool generateStatistics = false) =>
        NHibernateStateless = Own(
            OrderHibernateMapping.BuildStatelessWriteFactory(
                _connectionString,
                null,
                generateStatistics
            ),
            factory => new NHibernateOrderWrites(factory, null)
        );

    public void OpenNHibernateStatelessBatched(bool generateStatistics = false) =>
        NHibernateStatelessBatched = Own(
            OrderHibernateMapping.BuildStatelessWriteFactory(
                _connectionString,
                NHibernateOrderWrites.BatchSize,
                generateStatistics
            ),
            factory => new NHibernateOrderWrites(factory, NHibernateOrderWrites.BatchSize)
        );

    /// <summary>Disposes every pool and session factory opened, the last one first.</summary>
    public void Dispose() => DisposeFrom(_resources);

    private NpgsqlDataSource TorporDataSource(ILoggerFactory? loggerFactory)
    {
        var builder = new NpgsqlSlimDataSourceBuilder(_connectionString).EnableArrays();

        return (loggerFactory is null ? builder : builder.UseLoggerFactory(loggerFactory)).Build();
    }

    /// <summary>Takes ownership of <paramref name="resource"/> once the store over it is built.</summary>
    private TStore Own<TResource, TStore>(TResource resource, Func<TResource, TStore> build)
        where TResource : IDisposable
    {
        try
        {
            var store = build(resource);

            _resources.Push(resource);

            return store;
        }
        catch
        {
            resource.Dispose();

            throw;
        }
    }

    /// <summary>Opens every library and the Torpor control, for the host's verification.</summary>
    public static OrderStores OpenAll(string connectionString)
    {
        var stores = new OrderStores(connectionString);

        try
        {
            stores.OpenTorpor();
            stores.OpenTorporPerCommand();
            stores.OpenHandWrittenTags();
            stores.OpenEfCore();
            stores.OpenEfCoreCompiled();
            stores.OpenDapper();
            stores.OpenDapperAot();
            stores.OpenNHibernate();

            return stores;
        }
        catch
        {
            stores.Dispose();

            throw;
        }
    }

    /// <summary>A store of the benchmark's own entity (<see cref="OrderTag"/>), over a factory that maps only it.</summary>
    private static TorporTagStore TagStoreOver(DatabaseProvider provider) =>
        new(SessionFactory.Create(provider, TorporMappings.AddTo));

    // Recursion through finally: a resource that fails to dispose does not leak the rest.
    private static void DisposeFrom(Stack<IDisposable> resources)
    {
        if (!resources.TryPop(out var resource))
        {
            return;
        }

        try
        {
            resource.Dispose();
        }
        finally
        {
            DisposeFrom(resources);
        }
    }
}
