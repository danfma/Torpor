using System;

namespace Torpor.Spikes.Shipping;

public readonly record struct CarrierId
{
    private CarrierId(Guid value) => Value = value;

    public Guid Value { get; }

    public static CarrierId From(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("A carrier id cannot be empty.", nameof(value));
        }

        return new CarrierId(value);
    }

    public static implicit operator Guid(CarrierId self) => self.Value;
}
