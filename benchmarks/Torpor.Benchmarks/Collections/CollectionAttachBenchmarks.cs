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
/// calls it for a loaded row, which puts the customer's loader in its <c>LazyRef</c> and an
/// uninitialized <c>PersistentBag</c> in <c>_lines</c>. The loaders are created once, as a session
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

        // The first wiring creates the session's shared loaders; every later row reuses them.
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
            [new ChildSelection(lines.Shape, order.Associations.OneToMany[0].ForeignKeyColumn)]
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
                >(new NoOwnership<Order>())
            )
        );
    }

    /// <summary>A session that never loads: the benchmark never reads a lazy association.</summary>
    private sealed class NoLoaderSession : ILoaderSession
    {
        public bool IsDisposed => false;

        public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier => null;

        public void EnsureChild<TChild>(TChild child)
            where TChild : class =>
            throw new NotSupportedException("The benchmark never loads a collection.");

        public TEntity? Get<TEntity, TId>(TId id)
            where TEntity : class
            where TId : notnull, IEquatable<TId> =>
            throw new NotSupportedException("The benchmark never loads a reference.");

        public IList<TChild> ReadChildren<TChild>(
            string select,
            ICollectionOwnerKey ownerKey,
            object owner
        )
            where TChild : class =>
            throw new NotSupportedException("The benchmark never loads a collection.");

        public void ThrowIfCannotLoad() =>
            throw new NotSupportedException("The benchmark never loads a collection.");

        public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
            where TChild : class =>
            throw new NotSupportedException("The benchmark never loads a collection.");

        public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
            CollectionBatchRequest request,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("The benchmark never loads a collection.");

        public ValueTask<IList<TChild>> ReadChildrenAsync<TChild>(
            string select,
            ICollectionOwnerKey ownerKey,
            object owner,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("The benchmark never loads a collection.");
    }
}
