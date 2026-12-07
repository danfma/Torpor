using System;

namespace Ordering.Domain.Customers;

public readonly record struct CustomerId
{
    private CustomerId(Guid value) => Value = value;

    public Guid Value { get; }

    public static CustomerId From(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("A customer id cannot be empty.", nameof(value));
        }

        return new CustomerId(value);
    }

    public static implicit operator Guid(CustomerId self) => self.Value;
}
