using System;

namespace Torpor.Spikes.Shipping;

public readonly record struct ShipmentId
{
    private ShipmentId(Guid value) => Value = value;

    public Guid Value { get; }

    public static ShipmentId From(Guid value)
    {
        if (value == Guid.Empty)
        {
            throw new ArgumentException("A shipment id cannot be empty.", nameof(value));
        }

        return new ShipmentId(value);
    }

    public static implicit operator Guid(ShipmentId self) => self.Value;
}
