using System;
using Ordering.Domain.Orders;
using Torpor.Mapping.Conversion;

namespace Ordering.Persistence.Orders;

public sealed class OrderStatusConverter : IValueConverter<OrderStatus, string>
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
