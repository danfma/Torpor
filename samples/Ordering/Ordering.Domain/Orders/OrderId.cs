using System;

namespace Ordering.Domain.Orders;

public readonly record struct OrderId
{
    private OrderId(Guid value) => Value = value;

    public Guid Value { get; }

    public static OrderId From(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("An order id cannot be empty.", nameof(value));
        }

        return new OrderId(value);
    }

    public static implicit operator Guid(OrderId self) => self.Value;
}
