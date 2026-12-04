using System;
using System.Data;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>Stores an <see cref="OrderStatus"/> as the same lower-case text Torpor's sample writes.</summary>
public sealed class OrderStatusType() : ConvertedType<OrderStatus, string>(DbType.String)
{
    protected override OrderStatus FromProvider(string value) =>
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

    protected override object ToParameter(OrderStatus value) =>
        value == OrderStatus.Placed ? "placed" : "draft";
}
