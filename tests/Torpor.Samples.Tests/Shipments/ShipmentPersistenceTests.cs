using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using ShipmentContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Shipments.ShipmentPersistence,
    Torpor.Samples.Tests.Shipments.Shipment,
    System.Guid,
    Torpor.Samples.Tests.Shipments.ShipmentSnapshot
>;

namespace Torpor.Samples.Tests.Shipments;

public sealed class ShipmentPersistenceTests
{
    [Test]
    public async Task ReadsNullComponentColumnsAsNull()
    {
        using var reader = Row(complement: null, floor: null);

        var shipment = ShipmentContract.Hydrate(reader);

        await Assert.That(shipment.Destination.Street).IsEqualTo("Main St");
        await Assert.That(shipment.Destination.Complement).IsNull();
        await Assert.That(shipment.Destination.Floor).IsNull();
    }

    [Test]
    public async Task ReadsComponentColumnsWithValues()
    {
        using var reader = Row(complement: "Apt 2", floor: 3);

        var shipment = ShipmentContract.Hydrate(reader);

        await Assert.That(shipment.Destination).IsEqualTo(Address.From("Main St", "Apt 2", 3));
    }

    [Test]
    public async Task BindsNullComponentMembersAsTypedNulls()
    {
        var id = Guid.NewGuid();
        var binder = new RecordingBinder();

        ShipmentContract.BindInsert(
            new Shipment(id, Address.From("Main St", null, null)),
            binder.Sink()
        );

        await Assert
            .That(binder.ToString())
            .IsEqualTo($"Guid:{id} | String:Main St | String:NULL | Int32:NULL");
    }

    [Test]
    public async Task ChangedComponentSetsAllItsColumns()
    {
        using var reader = Row(complement: null, floor: 3);
        var shipment = ShipmentContract.Hydrate(reader);
        var snapshot = ShipmentContract.Capture(shipment);

        DestinationOf(shipment) = Address.From("Main St", "Apt 2", 3);

        await Assert.That(ShipmentContract.ChangedOrdinals(shipment, snapshot)).IsEqualTo("1,2,3");
    }

    [Test]
    public async Task VerifiesComponentWithNullableMembers()
    {
        await Assert.That(ShipmentContract.Verify).ThrowsNothing();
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

    [System.Runtime.CompilerServices.UnsafeAccessor(
        System.Runtime.CompilerServices.UnsafeAccessorKind.Field,
        Name = "_destination"
    )]
    private static extern ref Address DestinationOf(Shipment shipment);
}
