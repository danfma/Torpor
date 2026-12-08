using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Benchmarks.Database;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Reads one seeded <c>orders</c> row through the real Npgsql reader, with no round trip per
/// operation: the setup runs the query once and keeps the reader positioned on the row, which the
/// default (non-sequential) behaviour lets every column be read again. It measures what the getters
/// and the hydration code cost against the real driver, and what each getter allocates. A
/// development guide, not a public claim.
/// <para>
/// The getter rows stay in this class on purpose: they share the positioned reader with the
/// hydration rows, and they break a hydration row's cost down column by column in the same run.
/// </para>
/// </summary>
[MemoryDiagnoser]
public class NpgsqlRowBenchmarks : IDisposable
{
    private const string Query =
        "SELECT id, number, status, notes, placed_at, version, total_amount, total_currency, customer_id FROM orders WHERE id = $1";

    // The number of other orders the tracker replica's identity map holds, so the query path's
    // probe hashes and misses as in a session that has loaded rows.
    private const int TrackedOrders = 16;

    // The other orders both identity maps hold, the replica's and the hand-written one: seeded
    // rows 2 to 17, so every benchmark process probes the same keys in the same hash chains.
    private static readonly Order[] OtherOrders = SeededOrders(
        SeedOrders.ReadRow + 1,
        TrackedOrders
    );

    // Typed as the abstract base, as Session holds its trackers.
    private readonly EntityLoader<Order, OrderId> _loader = new GeneratedEntityLoader<
        Order,
        OrderId,
        OrderSnapshot,
        OrderPersistence
    >(OtherOrders);

    // The real tracker, typed as AddEntity reaches it, holding the same orders; it measures the
    // staged path, whose staging set is opened and dropped around each row.
    private readonly EntityTracker<Order> _tracker = TrackerOf(OtherOrders);

    // The hand-written identity map, holding the same orders as the replica's.
    private readonly Dictionary<OrderId, Order> _identityMap = IdentityMapOf(OtherOrders);

    // A resolved map of the query's columns, which are in shape order.
    private readonly ColumnMap _columnMap = NewColumnMap([0, 1, 2, 3, 4, 5, 6, 7, 8]);

    // The identifier the tracker replica was asked for, as Get passes it.
    private readonly OrderId _requestedId = SeedOrders.IdAt(SeedOrders.ReadRow);

    private NpgsqlDataSource _dataSource = null!;
    private NpgsqlConnection _connection = null!;
    private NpgsqlCommand _command = null!;
    private NpgsqlDataReader _reader = null!;

    // The same reader typed as the base class, as Torpor's provider-neutral generated code sees it.
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The virtual and generic virtual calls are what this benchmark measures."
    )]
    private DbDataReader _row = null!;

    [GlobalSetup]
    public void OpenReader()
    {
        _dataSource = NpgsqlDataSource.Create(BenchmarkDatabase.ConnectionString);
        _connection = _dataSource.OpenConnection();
        _command = new NpgsqlCommand(Query, _connection);

        _command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = _requestedId.Value });

        _reader = _command.ExecuteReader();

        if (!_reader.Read())
        {
            throw new InvalidOperationException("The seeded order to read is missing.");
        }

        _row = _reader;

        VerifyHydrated("Torpor", Torpor());
        VerifyHydrated("Torpor through a ColumnMap", TorporColumnMap());
        VerifyHydrated("Torpor through the tracker", TorporThroughTracker());
        VerifyHydrated("Torpor through the tracker's query path", TorporMaterialize());
        VerifyHydrated("Hand-written on NpgsqlDataReader", HandWrittenNpgsqlReader());
        VerifyHydrated("Hand-written on DbDataReader", HandWrittenDbDataReader());
        VerifyHydrated("Hand-written tracked on DbDataReader", HandWrittenTracked());
        VerifyHydrated("Hand-written tracked through a ColumnMap", HandWrittenTrackedColumnMap());
        VerifyHydrated("Torpor's query path without the probe", TorporMaterializeWithoutProbe());
        VerifyHydrated("Torpor's staged query path", TorporMaterializeStaged());
    }

    /// <summary>
    /// Torpor's generated <c>OrderPersistence.ReadId</c>, then <c>Hydrate</c> with that identifier,
    /// over <see cref="OrderedColumns"/>, through <see cref="DbDataReader"/>.
    /// </summary>
    [Benchmark(Baseline = true)]
    public Order Torpor() =>
        GeneratedHydration.Load<OrderPersistence, Order, OrderId, OrderSnapshot>(_row);

    /// <summary>
    /// The same generated code over a resolved <see cref="ColumnMap"/> (each shape ordinal mapped to
    /// itself), so every ordinal is an array read instead of a constant. It measures the direct,
    /// statically dispatched call; Phase 5's queries will reach it through the tracker's shared
    /// generic code, which this row does not measure.
    /// </summary>
    [Benchmark]
    public Order TorporColumnMap() =>
        GeneratedHydration.Load<OrderPersistence, Order, OrderId, OrderSnapshot, ColumnMap>(
            _row,
            _columnMap
        );

    /// <summary>
    /// The same generated <c>ReadId</c> and <c>Hydrate</c>, reached as the session reaches them: a virtual
    /// call on an abstract tracker whose override is shared generic code (a replica, see
    /// <see cref="GeneratedEntityLoader{TEntity, TId, TSnapshot, TPersistence}"/>).
    /// </summary>
    [Benchmark]
    public Order TorporThroughTracker() => _loader.Load(_row, _requestedId);

    /// <summary>
    /// The query path of Phase 5 (ADR-0006, Decision 8), reached as a query will reach it: a
    /// virtual, non-generic <c>Materialize(DbDataReader, ColumnMap, out bool)</c> on the abstract tracker,
    /// whose shared generic override calls <c>ReadId&lt;ColumnMap&gt;</c>, probes an identity map of
    /// <see cref="TrackedOrders"/> other orders and misses, then calls
    /// <c>Hydrate&lt;ColumnMap&gt;</c> (a replica of the miss, see
    /// <see cref="GeneratedEntityLoader{TEntity, TId, TSnapshot, TPersistence}"/>).
    /// </summary>
    [Benchmark]
    public Order TorporMaterialize() => _loader.Materialize(_row, _columnMap, out _);

    /// <summary>
    /// <see cref="TorporMaterialize"/> without the probe (a replica): <c>TorporMaterialize</c>
    /// minus this row is Torpor's probe, measured like the hand-written probe
    /// (<see cref="HandWrittenTrackedColumnMap"/> minus the hand-written row), with the virtual call
    /// and the shared code on both sides of the subtraction.
    /// </summary>
    [Benchmark]
    public Order TorporMaterializeWithoutProbe() =>
        _loader.MaterializeWithoutProbe(_row, _columnMap);

    /// <summary>
    /// The real tracker's staged path (ADR-0006, Decision 9), as a query outside an explicit
    /// transaction runs it, per row: the staging set is opened, the row probes the identity map and
    /// the set, is hydrated, probes the map again, is captured and staged, and the set is dropped.
    /// Dropping instead of publishing keeps the row a miss on every call; a real call opens and
    /// closes the set once, not per row.
    /// </summary>
    [Benchmark]
    public Order TorporMaterializeStaged()
    {
        _tracker.OpenStaging();

        var order = _tracker.MaterializeStaged(_row, _columnMap, out _);

        _tracker.DropStaged();

        return order;
    }

    /// <summary>Hand-written, built like the generated code, on the sealed <see cref="NpgsqlDataReader"/>.</summary>
    [Benchmark]
    public Order HandWrittenNpgsqlReader() => HandWrittenHydration.ReadIdAndHydrate(_reader);

    /// <summary>The same hand-written code through <see cref="DbDataReader"/>, as Torpor receives it.</summary>
    [Benchmark]
    public Order HandWrittenDbDataReader() => HandWrittenHydration.ReadIdAndHydrate(_row);

    /// <summary>
    /// The baseline of <see cref="TorporMaterialize"/>: the same hand-written code through
    /// <see cref="DbDataReader"/>, plus a lookup of the key in a
    /// <see cref="Dictionary{TKey, TValue}"/> of <see cref="TrackedOrders"/> other orders before
    /// hydrating, as a tracked query must (the gate decision of 2026-12-06, benchmark 0004). It
    /// reads at constant ordinals, where <see cref="TorporMaterialize"/> reads through a
    /// <see cref="ColumnMap"/>; <see cref="TorporColumnMap"/> against <see cref="Torpor"/> shows
    /// what the map costs.
    /// </summary>
    [Benchmark]
    public Order HandWrittenTracked() =>
        HandWrittenHydration.ReadIdProbeAndHydrate(_row, _identityMap);

    /// <summary>
    /// The baseline of <see cref="TorporMaterialize"/> since Phase 5 slice B: <see cref="HandWrittenTracked"/>
    /// reading every ordinal through the same <see cref="ColumnMap"/>, so the gate compares the
    /// tracker against hand-written code doing the same work.
    /// </summary>
    [Benchmark]
    public Order HandWrittenTrackedColumnMap() =>
        HandWrittenHydration.ReadIdProbeAndHydrate(_row, _columnMap, _identityMap);

    // One row per getter, each through DbDataReader as the generated code calls it: column 0 is
    // uuid, 1 text, 3 nullable text, 4 timestamptz, 5 integer and 6 numeric.

    [Benchmark]
    public Guid GetGuid() => _row.GetGuid(0);

    [Benchmark]
    public Guid GetFieldValueGuid() => _row.GetFieldValue<Guid>(0);

    [Benchmark]
    public string GetString() => _row.GetString(1);

    [Benchmark]
    public string GetFieldValueString() => _row.GetFieldValue<string>(1);

    [Benchmark]
    public bool IsDBNull() => _row.IsDBNull(3);

    /// <summary>The <c>timestamptz</c> column as Npgsql's default type, <see cref="DateTime"/>.</summary>
    [Benchmark]
    public DateTime GetDateTime() => _row.GetDateTime(4);

    /// <summary>The same column as the type Torpor maps it to, <see cref="DateTimeOffset"/>.</summary>
    [Benchmark]
    public DateTimeOffset GetFieldValueDateTimeOffset() => _row.GetFieldValue<DateTimeOffset>(4);

    [Benchmark]
    public int GetInt32() => _row.GetInt32(5);

    [Benchmark]
    public int GetFieldValueInt32() => _row.GetFieldValue<int>(5);

    [Benchmark]
    public decimal GetDecimal() => _row.GetDecimal(6);

    [Benchmark]
    public decimal GetFieldValueDecimal() => _row.GetFieldValue<decimal>(6);

    public void Dispose()
    {
        _reader?.Dispose();
        _command?.Dispose();
        _connection?.Dispose();
        _dataSource?.Dispose();
        GC.SuppressFinalize(this);
    }

    // Only Torpor creates a ColumnMap; the benchmark reaches its internal constructor through
    // UnsafeAccessor.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ColumnMap NewColumnMap(int[] readerOrdinals);

    private static Order[] SeededOrders(int firstRow, int count)
    {
        var orders = new Order[count];

        for (var index = 0; index < count; index++)
        {
            var row = firstRow + index;

            orders[index] = new Order(
                SeedOrders.IdAt(row),
                OrderNumber.From(SeedOrders.NumberAt(row)),
                Money.From(SeedOrders.AmountAt(row), CurrencyCode.From(SeedOrders.Currency))
            );
        }

        return orders;
    }

    private static EntityTracker<Order> TrackerOf(Order[] orders)
    {
        var model = new EntityModel<Order, OrderId, OrderSnapshot, OrderPersistence>();
        var lines = new EntityModel<OrderLine, Guid, OrderLineSnapshot, OrderLinePersistence>();

        // The select of the order's lines, as the compiled catalog renders it: attaching an order to
        // the tracker asks for the loader of its collection, which never loads here.
        var tracker = model.CreateTracker(
            new EntityStatements(
                model.Shape,
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional,
                [new ChildSelection(lines.Shape, model.Associations.OneToMany[0].ForeignKeyColumn)]
            ),
            flushRank: 0,
            new NoLoaderSession()
        );

        foreach (var order in orders)
        {
            tracker.Add(order);
        }

        return tracker;
    }

    private static Dictionary<OrderId, Order> IdentityMapOf(Order[] orders)
    {
        var identityMap = new Dictionary<OrderId, Order>(orders.Length);

        foreach (var order in orders)
        {
            identityMap.Add(order.Id, order);
        }

        return identityMap;
    }

    // Fails the run when the query's column order and the ordinals the code reads disagree.
    private static void VerifyHydrated(string reader, Order order)
    {
        var row = SeedOrders.ReadRow;

        var matches =
            order.Id == SeedOrders.IdAt(row)
            && order.Number.Value == SeedOrders.NumberAt(row)
            && order.Status == OrderStatus.Placed
            && order.Notes == SeedOrders.Notes
            && order.PlacedAt == SeedOrders.PlacedAt
            && order.Version == SeedOrders.Version
            && order.Total.Amount == SeedOrders.AmountAt(row)
            && order.Total.Currency.Value == SeedOrders.Currency;

        if (!matches)
        {
            throw new InvalidOperationException(
                $"{reader} hydrated an order that differs from seeded row {row}."
            );
        }
    }

    /// <summary>The session of a tracker that never loads: the benchmark's orders hold no unloaded reference.</summary>
    private sealed class NoLoaderSession : ILoaderSession
    {
        public bool IsDisposed => false;

        public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier => null;

        public void EnsureChild<TChild>(TChild child)
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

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
            throw new NotSupportedException("This session loads no collection.");

        public void ThrowIfCannotLoad() =>
            throw new NotSupportedException("This session loads no collection.");

        public List<TChild>[] ReadChildrenBatch<TChild>(CollectionBatchRequest request)
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public ValueTask<List<TChild>[]> ReadChildrenBatchAsync<TChild>(
            CollectionBatchRequest request,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");

        public ValueTask<IList<TChild>> ReadChildrenAsync<TChild>(
            string select,
            ICollectionOwnerKey ownerKey,
            object owner,
            CancellationToken cancellationToken
        )
            where TChild : class =>
            throw new NotSupportedException("This session loads no collection.");
    }
}
