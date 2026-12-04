using System;
using System.Runtime.CompilerServices;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;

namespace Ordering.Dapper.Orders;

/// <summary>
/// Rebuilds an <see cref="Order"/> from column values the way hand-written data access would with a
/// persistence-ignorant domain: <see cref="UnsafeAccessorAttribute"/> reaches the private constructor
/// and fields, with no reflection. It is the same technique Torpor's generated code uses, so the
/// baselines and Torpor build the same object graph.
/// </summary>
public static class OrderRestoration
{
    /// <summary>Rebuilds an order from a Dapper row.</summary>
    public static Order Restore(OrderRow row) =>
        Restore(
            row.Id,
            row.Number,
            row.Status,
            row.Notes,
            row.PlacedAt is { } placedAt ? new DateTimeOffset(placedAt, TimeSpan.Zero) : null,
            row.Version,
            row.TotalAmount,
            row.TotalCurrency
        );

    /// <summary>Rebuilds an order from the values of one row, in column order.</summary>
    public static Order Restore(
        Guid id,
        string number,
        string status,
        string? notes,
        DateTimeOffset? placedAt,
        int version,
        decimal totalAmount,
        string totalCurrency
    )
    {
        var order = Accessors.NewOrder();

        Accessors.Id(order) = OrderId.From(id);
        Accessors.SetNumber(order, OrderNumber.From(number));
        Accessors.Status(order) = StatusFrom(status);
        Accessors.Notes(order) = notes;
        Accessors.PlacedAt(order) = placedAt;
        Accessors.Version(order) = version;
        Accessors.Total(order) = Accessors.NewMoney(totalAmount, CurrencyCode.From(totalCurrency));

        return order;
    }

    private static OrderStatus StatusFrom(string status) =>
        status switch
        {
            "draft" => OrderStatus.Draft,
            "placed" => OrderStatus.Placed,
            _ => throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Unknown order status."
            ),
        };

    private static class Accessors
    {
        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        public static extern Order NewOrder();

        [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
        public static extern ref OrderId Id(Order order);

        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Number")]
        public static extern void SetNumber(Order order, OrderNumber number);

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

        [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
        public static extern Money NewMoney(decimal amount, CurrencyCode currency);
    }
}
