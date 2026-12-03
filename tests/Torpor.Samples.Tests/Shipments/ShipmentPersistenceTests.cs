using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Shipments;

public sealed class ShipmentPersistenceTests
{
    [Test]
    public async Task ReadsNullComponentColumnsAsNull()
    {
        using var reader = Row(complement: null, floor: null);

        var shipment = ShipmentPersistence.Hydrate(reader);

        await Assert.That(shipment.Destination.Street).IsEqualTo("Main St");
        await Assert.That(shipment.Destination.Complement).IsNull();
        await Assert.That(shipment.Destination.Floor).IsNull();
    }

    [Test]
    public async Task ReadsComponentColumnsWithValues()
    {
        using var reader = Row(complement: "Apt 2", floor: 3);

        var shipment = ShipmentPersistence.Hydrate(reader);

        await Assert.That(shipment.Destination).IsEqualTo(Address.From("Main St", "Apt 2", 3));
    }

    [Test]
    public async Task VerifiesComponentWithNullableMembers()
    {
        await Assert.That(ShipmentPersistence.Verify).ThrowsNothing();
    }

    private static RowReader Row(string? complement, int? floor)
    {
        var reader = new RowReader([
            ("id", Guid.NewGuid()),
            ("destination_street", "Main St"),
            ("destination_complement", complement),
            ("destination_floor", floor),
        ]);

        reader.Read();

        return reader;
    }
}
