using Torpor.Spikes.SharedKernel;
using Torpor.Spikes.Shipping.LazyLoading;

namespace Torpor.Spikes.Shipping;

/// <summary>Second option-B domain assembly, with its own generated <see cref="LazyRef{T, TId}"/>.</summary>
public sealed class Shipment : AggregateRoot<ShipmentId>
{
    private LazyRef<Carrier, CarrierId> _carrier;

    public Shipment(ShipmentId id)
        : base(id) { }

    // Used only by hydration.
    private Shipment() { }

    public Carrier? Carrier => _carrier.Value;
}
