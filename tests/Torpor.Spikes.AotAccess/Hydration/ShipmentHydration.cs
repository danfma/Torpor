using System.Runtime.CompilerServices;
using Torpor.Spikes.Shipping;
using Torpor.Spikes.Shipping.LazyLoading;

namespace Torpor.Spikes.AotAccess.Hydration;

internal static class ShipmentHydration
{
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern Shipment Create();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_carrier")]
    public static extern ref LazyRef<Carrier, CarrierId> Carrier(Shipment shipment);

    // Wrong on purpose: `_version` is declared on the base class, not on Shipment.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
    public static extern ref int VersionThroughDerivedType(Shipment shipment);
}
