using System;
using System.Threading.Tasks;
using Torpor.Spikes.AotAccess.Hydration;
using Torpor.Spikes.Shipping;

namespace Torpor.Spikes.AotAccess;

/// <summary>Private fields declared on a generic base class that lives in another assembly.</summary>
public sealed class InheritanceAccessTests
{
    [Test]
    public async Task WritesBaseClassFieldsThroughDeclaringType()
    {
        var shipment = ShipmentHydration.Create();
        var id = ShipmentId.From(Guid.NewGuid());

        AggregateRootHydration<ShipmentId>.Id(shipment) = id;
        AggregateRootHydration<ShipmentId>.Version(shipment) = 7;

        await Assert.That(shipment.Id).IsEqualTo(id);
        await Assert.That(shipment.Version).IsEqualTo(7);
    }

    [Test]
    public async Task CannotReachBaseClassFieldThroughDerivedType()
    {
        var shipment = ShipmentHydration.Create();

        await Assert
            .That(() => ShipmentHydration.VersionThroughDerivedType(shipment))
            .Throws<MissingFieldException>();
    }
}
