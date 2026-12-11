using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Benchmarks.Hydration;
using Torpor.Benchmarks.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Benchmarks.Collections;

/// <summary>
/// What a hydrated <see cref="Order"/> costs once its lazy associations are wired (ADR-0008 and
/// ADR-0009), on one in-memory row: <see cref="Hydrate"/> is the generated <c>ReadId</c> and
/// <c>Hydrate</c> alone; <see cref="HydrateAndAttach"/> adds <c>AttachLoaders</c> as the tracker
/// calls it for a loaded row, which puts an uninitialized <c>PersistentBag</c> in <c>_lines</c> (a
/// many-to-one reference holds no loader since ADR-0022). The loaders are created once, as a session
/// creates them on its first row, so the difference is the per-entity cost: the bag (benchmark note
/// 0005).
/// </summary>
[MemoryDiagnoser]
public class CollectionAttachBenchmarks : IDisposable
{
    private readonly InMemoryOrderReader _reader = new();
    private readonly AssociationLoaders _loaders = LoadersOfOrder();

    // Typed as the base class, as Torpor's provider-neutral generated code sees it.
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The virtual calls on DbDataReader are what the generated code makes."
    )]
    private DbDataReader _row = null!;

    [GlobalSetup]
    public void PositionReader()
    {
        _reader.Read();
        _row = _reader;

        // The loaders object exists already; the first wiring creates its per-edge loaders on first use
        // and warms the code, so every later row reuses them.
        _ = HydrateAndAttach();
    }

    [Benchmark(Baseline = true)]
    public Order Hydrate() =>
        GeneratedHydration.Load<OrderPersistence, Order, OrderId, OrderSnapshot>(_row);

    [Benchmark]
    public Order HydrateAndAttach()
    {
        var order = Hydrate();

        Attach<OrderPersistence, Order, OrderId, OrderSnapshot>(order, _loaders);

        return order;
    }

    public void Dispose()
    {
        _reader.Dispose();
        GC.SuppressFinalize(this);
    }

    private static void Attach<TPersistence, TEntity, TId, TSnapshot>(
        TEntity entity,
        AssociationLoaders loaders
    )
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct =>
        TPersistence.AttachLoaders(entity, loaders, EntityOrigin.Loaded);

    // As EntityModel builds them for a session: the select of the lines and the order's key.
    private static AssociationLoaders LoadersOfOrder()
    {
        var order = new EntityModel<Order, OrderId, OrderSnapshot, OrderPersistence>();
        var lines = new EntityModel<OrderLine, Guid, OrderLineSnapshot, OrderLinePersistence>();

        var statements = new EntityStatements(
            order.Shape,
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            [new ChildSelection(lines.Shape, order.Associations.OneToMany[0].ForeignKey)]
        );

        return AssociationLoaders.For(
            new NoLoaderSession(),
            typeof(Order),
            order.Associations,
            new CollectionSupport(
                statements.CollectionSelects,
                statements.CollectionArraySelects,
                new CollectionOwnerKey<
                    Order,
                    OrderId,
                    OrderSnapshot,
                    OrderPersistence,
                    NoOwnership<Order>
                >(new NoOwnership<Order>()),
                statements.CollectionOwnedKeys
            )
        );
    }
}
