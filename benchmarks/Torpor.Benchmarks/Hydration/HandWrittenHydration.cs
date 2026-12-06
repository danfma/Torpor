using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;
using Ordering.Persistence.Orders;
using Ordering.Persistence.Pricing;
using Torpor.Sql;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// Hand-written hydration that builds the order exactly as the generated <c>OrderPersistence</c>
/// does: it reads the key once (<c>ReadId</c>), then hydrates with it (<c>Hydrate</c>), with the
/// same accessors, converters and getters, the reader as a parameter and constant ordinals (what
/// <c>OrderedColumns</c> folds to). The overloads differ only in the reader's static type. They are
/// written out rather than generic, because a method generic over a class reader type runs as
/// shared code and would lose the sealed type the first two overloads exist to measure.
/// </summary>
internal static class HandWrittenHydration
{
    public static Order ReadIdAndHydrate(NpgsqlDataReader reader) =>
        Hydrate(reader, ReadId(reader));

    private static OrderId ReadId(NpgsqlDataReader reader) =>
        OrderIdConverter.FromProvider(reader.GetGuid(0));

    private static Order Hydrate(NpgsqlDataReader reader, OrderId id)
    {
        var order = Accessors.Instantiate();

        Accessors.Id(order) = id;
        Accessors.Number(order) = OrderNumberConverter.FromProvider(reader.GetString(1));
        Accessors.Status(order) = OrderStatusConverter.FromProvider(reader.GetString(2));
        Accessors.Notes(order) = reader.IsDBNull(3) ? null : reader.GetString(3);

        Accessors.PlacedAt(order) = reader.IsDBNull(4)
            ? null
            : reader.GetFieldValue<DateTimeOffset>(4);

        Accessors.Version(order) = reader.GetInt32(5);

        var total = default(Money);

        Accessors.Amount(ref total) = reader.GetDecimal(6);
        Accessors.Currency(ref total) = CurrencyCodeConverter.FromProvider(reader.GetString(7));
        Accessors.Total(order) = total;

        return order;
    }

    public static Order ReadIdAndHydrate(InMemoryOrderReader reader) =>
        Hydrate(reader, ReadId(reader));

    private static OrderId ReadId(InMemoryOrderReader reader) =>
        OrderIdConverter.FromProvider(reader.GetGuid(0));

    private static Order Hydrate(InMemoryOrderReader reader, OrderId id)
    {
        var order = Accessors.Instantiate();

        Accessors.Id(order) = id;
        Accessors.Number(order) = OrderNumberConverter.FromProvider(reader.GetString(1));
        Accessors.Status(order) = OrderStatusConverter.FromProvider(reader.GetString(2));
        Accessors.Notes(order) = reader.IsDBNull(3) ? null : reader.GetString(3);

        Accessors.PlacedAt(order) = reader.IsDBNull(4)
            ? null
            : reader.GetFieldValue<DateTimeOffset>(4);

        Accessors.Version(order) = reader.GetInt32(5);

        var total = default(Money);

        Accessors.Amount(ref total) = reader.GetDecimal(6);
        Accessors.Currency(ref total) = CurrencyCodeConverter.FromProvider(reader.GetString(7));
        Accessors.Total(order) = total;

        return order;
    }

    public static Order ReadIdAndHydrate(DbDataReader reader) => Hydrate(reader, ReadId(reader));

    /// <summary>
    /// The same hydration as a tracked query needs it: the key is looked up in an identity map
    /// first, and only a miss is hydrated. The map is a plain <see cref="Dictionary{TKey, TValue}"/>,
    /// the baseline for the probe of Torpor's query path; the row must miss.
    /// </summary>
    public static Order ReadIdProbeAndHydrate(
        DbDataReader reader,
        Dictionary<OrderId, Order> identityMap
    )
    {
        var id = ReadId(reader);

        if (identityMap.TryGetValue(id, out _))
        {
            throw TrackedRow();
        }

        return Hydrate(reader, id);
    }

    private static OrderId ReadId(DbDataReader reader) =>
        OrderIdConverter.FromProvider(reader.GetGuid(0));

    /// <summary>
    /// <see cref="ReadIdProbeAndHydrate(DbDataReader, Dictionary{OrderId, Order})"/> through a
    /// resolved <see cref="ColumnMap"/>: every ordinal is read from the map, as Torpor's query path
    /// reads it, so the only difference left to Torpor's row is the tracker itself.
    /// </summary>
    public static Order ReadIdProbeAndHydrate(
        DbDataReader reader,
        ColumnMap columns,
        Dictionary<OrderId, Order> identityMap
    )
    {
        var id = OrderIdConverter.FromProvider(reader.GetGuid(columns[0]));

        if (identityMap.TryGetValue(id, out _))
        {
            throw TrackedRow();
        }

        return Hydrate(reader, columns, id);
    }

    private static Order Hydrate(DbDataReader reader, ColumnMap columns, OrderId id)
    {
        var order = Accessors.Instantiate();

        Accessors.Id(order) = id;
        Accessors.Number(order) = OrderNumberConverter.FromProvider(reader.GetString(columns[1]));
        Accessors.Status(order) = OrderStatusConverter.FromProvider(reader.GetString(columns[2]));
        Accessors.Notes(order) = reader.IsDBNull(columns[3]) ? null : reader.GetString(columns[3]);

        Accessors.PlacedAt(order) = reader.IsDBNull(columns[4])
            ? null
            : reader.GetFieldValue<DateTimeOffset>(columns[4]);

        Accessors.Version(order) = reader.GetInt32(columns[5]);

        var total = default(Money);

        Accessors.Amount(ref total) = reader.GetDecimal(columns[6]);
        Accessors.Currency(ref total) = CurrencyCodeConverter.FromProvider(
            reader.GetString(columns[7])
        );
        Accessors.Total(order) = total;

        return order;
    }

    private static Order Hydrate(DbDataReader reader, OrderId id)
    {
        var order = Accessors.Instantiate();

        Accessors.Id(order) = id;
        Accessors.Number(order) = OrderNumberConverter.FromProvider(reader.GetString(1));
        Accessors.Status(order) = OrderStatusConverter.FromProvider(reader.GetString(2));
        Accessors.Notes(order) = reader.IsDBNull(3) ? null : reader.GetString(3);

        Accessors.PlacedAt(order) = reader.IsDBNull(4)
            ? null
            : reader.GetFieldValue<DateTimeOffset>(4);

        Accessors.Version(order) = reader.GetInt32(5);

        var total = default(Money);

        Accessors.Amount(ref total) = reader.GetDecimal(6);
        Accessors.Currency(ref total) = CurrencyCodeConverter.FromProvider(reader.GetString(7));
        Accessors.Total(order) = total;

        return order;
    }

    // Out of the measured method, so the throw adds no code to its body.
    private static InvalidOperationException TrackedRow() =>
        new("The hand-written tracked row measures a miss, but the row's key is tracked.");

    private static class Accessors
    {
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        public static extern Order Instantiate();

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
        public static extern ref OrderId Id(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Number>k__BackingField")]
        public static extern ref OrderNumber Number(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_status")]
        public static extern ref OrderStatus Status(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_notes")]
        public static extern ref string? Notes(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_placedAt")]
        public static extern ref DateTimeOffset? PlacedAt(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
        public static extern ref int Version(VersionedEntity entity);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_total")]
        public static extern ref Money Total(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
        public static extern ref decimal Amount(ref Money total);

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<Currency>k__BackingField")]
        public static extern ref CurrencyCode Currency(ref Money total);
    }
}
