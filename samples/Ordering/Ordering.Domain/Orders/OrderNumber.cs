using System;

namespace Ordering.Domain.Orders;

public readonly record struct OrderNumber
{
    private OrderNumber(string value) => Value = value;

    public string Value { get; }

    public static OrderNumber From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return new OrderNumber(value.Trim());
    }

    public static implicit operator string(OrderNumber self) => self.Value;
}
