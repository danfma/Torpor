using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Shipments;

public sealed class ShipmentMapping : ClassMapping<Shipment>
{
    public ShipmentMapping()
    {
        Table("shipments");
        Id<Guid>("_id");

        Component<Address>("_destination", destination =>
        {
            destination.Property(address => address.Street);
            destination.Property(address => address.Complement);
            destination.Property(address => address.Floor);
        });
    }
}
