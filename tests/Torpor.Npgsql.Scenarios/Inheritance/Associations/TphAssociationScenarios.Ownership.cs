using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>Owner guards and eviction over the hierarchy (ADR-0024, ADR-0031).</summary>
public abstract partial class TphAssociationScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnEvictedSubtypeMemberLeavesAnUnloadedCollection(SessionApi api)
    {
        var factory = await FactoryAsync();
        var garageId = Guid.NewGuid();
        var carId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new Garage(garageId));
            seed.Add(new Car(carId) { Plate = "E" });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var garage = (await session.Get<Garage, Guid>(api, garageId))!;
        var car = (await session.Get<Car, Guid>(api, carId))!;

        garage.Showroom.Add(car);
        session.Evict(car);
        await session.Initialize(api, garage.Showroom);

        await Assert.That(garage.Showroom.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChangeToACollectionAdvancesTheVersionOfItsOwnerOnly(SessionApi api)
    {
        var factory = await FactoryAsync();
        var garageId = Guid.NewGuid();
        var carId = Guid.NewGuid();
        var tripId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId) { Plate = "G" };

            car.Trips.Add(new Trip(tripId) { CarId = carId });
            seed.Add(new Garage(garageId));
            seed.Add(car);
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var garage = (await session.Get<Garage, Guid>(api, garageId))!;
        var vehicle = (await session.Get<Vehicle, Guid>(api, carId))!;
        var loaded = (Car)vehicle;

        await session.Initialize(api, loaded, CarTrips);
        await session.Initialize(api, garage, GarageVehicles);
        loaded.Trips.Clear();
        garage.Vehicles.Add(vehicle);
        vehicle.GarageId = garageId;
        await session.Flush(api);

        await Assert.That(loaded.Version).IsEqualTo(2);
        await Assert.That(garage.Version).IsEqualTo(2);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EvictAndClearForgetASubtypeThatOwnsCollections(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId) { Plate = "V" };

            car.Trips.Add(new Trip(Guid.NewGuid()) { CarId = carId });
            seed.Add(car);
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var evicted = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, evicted, CarTrips);
        evicted.Trips.Clear();

        await Assert.That(session.IsDirty()).IsTrue();

        session.Evict(evicted);

        var cleared = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, cleared, CarTrips);
        cleared.Plate = "changed";
        session.Clear();

        await Assert.That(session.IsDirty()).IsFalse();

        var reloaded = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, reloaded, CarTrips);

        await Assert.That(reloaded.Trips.Count).IsEqualTo(1);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABatchLoadOfASubtypeCollectionPassesOverTrackedSiblings(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId) { Plate = "B" };

            car.Features.Add("radio");
            car.Trips.Add(new Trip(Guid.NewGuid()) { CarId = carId });
            seed.Add(car);
            seed.Add(new Truck(truckId) { Plate = "S" });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        // The sibling is tracked first, so the batch walks past it in the shared identity map.
        var truck = (await session.Get<Vehicle, Guid>(api, truckId))!;
        var loaded = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, loaded.Trips);
        await session.Initialize(api, loaded.Features);

        await Assert.That(loaded.Trips.Count).IsEqualTo(1);
        await Assert.That(loaded.Features.Count).IsEqualTo(1);

        session.Delete(truck);
        await session.Flush(api);

        await Assert.That(await session.Get<Vehicle, Guid>(api, truckId)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANewKeyOwnedMemberInNoOwnersCollectionIsRefused(SessionApi api)
    {
        var factory = await FactoryAsync();

        await using var session = factory.OpenSession();

        session.Add(new Trailer(Guid.NewGuid()) { Plate = "O" });

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Trailer");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADescriptorOfASubtypeMemberTypedByTheRootIsRefused(SessionApi api)
    {
        var factory = await FactoryAsync();

        await using var session = factory.OpenSession();

        var vehicle = new Truck(Guid.NewGuid()) { Plate = "D" };
        var rootTrips = OneToManyAssociation<Vehicle, Trip>.Generated(VehicleMap.Shape, 0, "Trips");

        session.Add(vehicle);

        await Assert
            .That(async () => await session.Initialize(api, (Vehicle)vehicle, rootTrips))
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovingAMemberOfAKeyOwningSubtypeCollectionDeletesItsRowOnly(SessionApi api)
    {
        var (depotId, keptId, removedId, carId) = await SeedDepotAsync(api);
        var factory = await FactoryAsync();

        await using var session = factory.OpenSession();

        var car = (await session.Get<Car, Guid>(api, carId))!;
        var depot = (await session.Get<Depot, Guid>(api, depotId))!;

        await session.Initialize(api, depot, DepotTrailers);

        depot.Trailers.Remove(depot.Trailers.Single(trailer => trailer.Id == removedId));
        car.Plate = "C2";
        await session.Flush(api);

        await Assert.That(await VehicleExistsAsync(removedId)).IsFalse();
        await Assert.That(await DepotOfAsync(keptId)).IsEqualTo(depotId);
        await Assert.That(await VehicleExistsAsync(carId)).IsTrue();
        await Assert.That(car.Version).IsEqualTo(2);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingTheOwnerOfAKeyOwningSubtypeCollectionDeletesItsMembersOnly(
        SessionApi api
    )
    {
        var (depotId, keptId, removedId, carId) = await SeedDepotAsync(api);
        var factory = await FactoryAsync();

        await using var session = factory.OpenSession();

        var car = (await session.Get<Car, Guid>(api, carId))!;
        var depot = (await session.Get<Depot, Guid>(api, depotId))!;

        session.Delete(depot);
        await session.Flush(api);

        await Assert.That(await VehicleExistsAsync(keptId)).IsFalse();
        await Assert.That(await VehicleExistsAsync(removedId)).IsFalse();
        await Assert.That(await VehicleExistsAsync(carId)).IsTrue();
        await Assert.That(session.Contains(car)).IsTrue();
        await Assert.That(car.Version).IsEqualTo(1);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    /// <summary>A depot with two trailers, and a car that no depot owns.</summary>
    private async Task<(Guid Depot, Guid First, Guid Second, Guid Car)> SeedDepotAsync(
        SessionApi api
    )
    {
        var factory = await FactoryAsync();

        var ids = (
            Depot: Guid.NewGuid(),
            First: Guid.NewGuid(),
            Second: Guid.NewGuid(),
            Car: Guid.NewGuid()
        );

        await using var seed = factory.OpenSession();

        var depot = new Depot(ids.Depot);

        depot.Trailers.Add(new Trailer(ids.First) { Plate = "T1" });
        depot.Trailers.Add(new Trailer(ids.Second) { Plate = "T2" });
        seed.Add(depot);
        seed.Add(new Car(ids.Car) { Plate = "C" });
        await seed.Flush(api);

        return ids;
    }

    private async Task<bool> VehicleExistsAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT 1 FROM tph_fleet.vehicles WHERE id = '{id}'"
        );

        return await command.ExecuteScalarAsync() is not null;
    }
}
