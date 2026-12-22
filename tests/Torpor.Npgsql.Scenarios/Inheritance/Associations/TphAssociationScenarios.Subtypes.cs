using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>Associations loaded from and into one subtype beside its siblings.</summary>
public abstract partial class TphAssociationScenarios
{
    private static readonly ManyToOneAssociation<Car, Garage> CarShowroom = ManyToOneAssociation<
        Car,
        Garage
    >.Generated(VehicleMap.Shape, 1, "Showroom");

    private static readonly OneToManyAssociation<Garage, Truck> GarageTrucks = OneToManyAssociation<
        Garage,
        Truck
    >.Generated(SiblingKeyMap.Shape, 0, "Trucks");

    private static readonly OneToManyAssociation<Garage, Car> GarageCars = OneToManyAssociation<
        Garage,
        Car
    >.Generated(SiblingKeyMap.Shape, 1, "Cars");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReferenceDeclaredOnASubtypeLoadsBesideATrackedSibling(SessionApi api)
    {
        var factory = await FactoryAsync();
        var garageId = Guid.NewGuid();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var garage = new Garage(garageId);

            seed.Add(garage);
            seed.Add(new Car(carId) { Plate = "C", Showroom = garage });
            seed.Add(new Truck(truckId) { Plate = "T" });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var truck = (await session.Get<Vehicle, Guid>(api, truckId))!;
        var car = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, car, CarShowroom);

        await Assert.That(car.Showroom.Target.Id).IsEqualTo(garageId);
        await Assert.That(session.Contains(truck)).IsTrue();
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SiblingSubtypeCollectionsOverOneBackReferenceHoldTheirOwnRows(SessionApi api)
    {
        await FactoryAsync();

        var factory = Compile(static catalog =>
            RegisterFleet<SiblingKeyMap>(catalog, filtered: true)
        );

        var garageId = Guid.NewGuid();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new Garage(garageId));
            seed.Add(new Car(carId) { Plate = "C", GarageId = garageId });
            seed.Add(new Truck(truckId) { Plate = "T", GarageId = garageId });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var garage = (await session.Get<Garage, Guid>(api, garageId))!;

        await session.Initialize(api, garage, GarageTrucks);
        await session.Initialize(api, garage, GarageCars);

        await Assert.That(Ids(garage.Trucks)).IsEqualTo(Ids(truckId));
        await Assert.That(Ids(garage.Showroom)).IsEqualTo(Ids(carId));
    }
}
