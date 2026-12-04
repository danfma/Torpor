using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Dapper;
using Ordering.Dapper.Orders;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Turns one in-memory row into an <see cref="Order"/>. A development guide for the generated read
/// path (ADR-0004 prototype 2), not a public claim: no driver, no I/O, one row.
/// </summary>
[MemoryDiagnoser]
public class HydrationBenchmarks : IDisposable
{
    private readonly InMemoryOrderReader _reader = new();
    private Func<DbDataReader, OrderRow> _dapperRow = null!;

    // The same reader typed as the base class, as Torpor's provider-neutral generated code sees it.
    // Through the sealed type, the compiler calls this reader's tiny getters directly and inlines
    // them, with no type guard and no generic virtual dispatch; see benchmark report 0002.
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The virtual and generic virtual calls are what this row measures."
    )]
    private DbDataReader _row = null!;

    [GlobalSetup]
    public void PositionReader() => PositionOnRow();

    // Separate, so the other benchmarks also run under Native AOT: Dapper's parser emits IL.
    [GlobalSetup(Target = nameof(Dapper))]
    public void PrepareDapper()
    {
        PositionOnRow();
        _dapperRow = _reader.GetRowParser<OrderRow>();
    }

    /// <summary>Torpor's generated <c>OrderPersistence.Hydrate</c>.</summary>
    [Benchmark(Baseline = true)]
    public Order Torpor() => Hydrate<OrderPersistence, Order, OrderId, OrderSnapshot>(_row);

    /// <summary>The same typed getters, written by hand: the floor for this entity.</summary>
    [Benchmark]
    public Order HandWrittenTypedGetters() =>
        OrderRestoration.Restore(
            _reader.GetGuid(0),
            _reader.GetString(1),
            _reader.GetString(2),
            _reader.IsDBNull(3) ? null : _reader.GetString(3),
            _reader.IsDBNull(4) ? null : _reader.GetFieldValue<DateTimeOffset>(4),
            _reader.GetInt32(5),
            _reader.GetDecimal(6),
            _reader.GetString(7)
        );

    /// <summary>
    /// The same typed getters through <see cref="DbDataReader"/>: the floor for provider-neutral code.
    /// </summary>
    [Benchmark]
    public Order HandWrittenTypedGettersDbDataReader() =>
        OrderRestoration.Restore(
            _row.GetGuid(0),
            _row.GetString(1),
            _row.GetString(2),
            _row.IsDBNull(3) ? null : _row.GetString(3),
            _row.IsDBNull(4) ? null : _row.GetFieldValue<DateTimeOffset>(4),
            _row.GetInt32(5),
            _row.GetDecimal(6),
            _row.GetString(7)
        );

    /// <summary>Hand-written with <c>GetFieldValue&lt;T&gt;</c> for every column.</summary>
    [Benchmark]
    public Order HandWrittenGetFieldValue() =>
        OrderRestoration.Restore(
            _reader.GetFieldValue<Guid>(0),
            _reader.GetFieldValue<string>(1),
            _reader.GetFieldValue<string>(2),
            _reader.IsDBNull(3) ? null : _reader.GetFieldValue<string>(3),
            _reader.IsDBNull(4) ? null : _reader.GetFieldValue<DateTimeOffset>(4),
            _reader.GetFieldValue<int>(5),
            _reader.GetFieldValue<decimal>(6),
            _reader.GetFieldValue<string>(7)
        );

    /// <summary>Dapper's cached row parser into its row type, then the same restoration.</summary>
    [Benchmark]
    public Order Dapper() => OrderRestoration.Restore(_dapperRow(_reader));

    public void Dispose()
    {
        _reader.Dispose();
        GC.SuppressFinalize(this);
    }

    private void PositionOnRow()
    {
        _reader.Read();
        _row = _reader;
    }

    private static TEntity Hydrate<TPersistence, TEntity, TId, TSnapshot>(DbDataReader reader)
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => TPersistence.Hydrate(reader);
}
