using System;
using Ordering.Domain.Orders;
using Torpor.Conversion;

namespace Torpor.Benchmarks.Hydration;

/// <summary>
/// The hand-written converter of the hydration baseline: what the generated enum converter replaces
/// in the sample, kept here so the hand-written rows stay what they were measured as.
/// </summary>
internal sealed class OrderStatusConverter : IValueConverter<OrderStatus, string>
{
    public static string ToProvider(OrderStatus value) =>
        value switch
        {
            OrderStatus.Draft => "draft",
            OrderStatus.Placed => "placed",
            _ => throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Unknown order status."
            ),
        };

    public static OrderStatus FromProvider(string value) =>
        value switch
        {
            "draft" => OrderStatus.Draft,
            "placed" => OrderStatus.Placed,
            _ => throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Unknown order status."
            ),
        };
}
