using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>References and collections over one table-per-hierarchy root (ADR-0034, Slice 5).</summary>
public abstract partial class TphAssociationScenarios(ScenarioDatabase database)
{
    private static readonly ConditionalWeakTable<ScenarioDatabase, SchemaGate> SchemaGates = [];

    private static readonly ManyToOneAssociation<Ticket, Vehicle> TicketVehicle =
        ManyToOneAssociation<Ticket, Vehicle>.Generated(TicketMap.Shape, 0, "Vehicle");

    private static readonly ManyToOneAssociation<Ticket, Car> TicketCar = ManyToOneAssociation<
        Ticket,
        Car
    >.Generated(TicketMap.Shape, 1, "Car");

    private static readonly OneToManyAssociation<Garage, Vehicle> GarageVehicles =
        OneToManyAssociation<Garage, Vehicle>.Generated(GarageMap.Shape, 0, "Vehicles");

    private static readonly OneToManyAssociation<Garage, Car> GarageShowroom = OneToManyAssociation<
        Garage,
        Car
    >.Generated(GarageMap.Shape, 1, "Showroom");

    private static readonly OneToManyAssociation<Car, Trip> CarTrips = OneToManyAssociation<
        Car,
        Trip
    >.Generated(VehicleMap.Shape, 0, "Trips");

    private static readonly OneToManyAssociation<Depot, Trailer> DepotTrailers =
        OneToManyAssociation<Depot, Trailer>.Generated(DepotMap.Shape, 0, "Trailers");

    [Test]
    public async Task ValidateSchemaAcceptsTheAssociationHierarchies()
    {
        var factory = await FactoryAsync();
        var contracts = Compile(ContractSchema.Register);

        await factory.ValidateSchemaAsync();
        await contracts.ValidateSchemaAsync();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RootAndSubtypeReferencesToOneRowResolveToOneInstance(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId) { Plate = "R1", Seats = 5 };

            seed.Add(car);
            seed.Add(new Ticket(ticketId) { Vehicle = car, Car = car });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var ticket = (await session.Get<Ticket, Guid>(api, ticketId))!;

        await session.Initialize(api, ticket, TicketCar);
        await session.Initialize(api, ticket, TicketVehicle);

        await Assert.That(ReferenceEquals(ticket.Vehicle.Target, ticket.Car.Target)).IsTrue();
        await Assert.That(ticket.Car.Target.Seats).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeReferenceToASiblingRowThrowsWrongClass(SessionApi api)
    {
        var factory = await FactoryAsync();
        var truckId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new Truck(truckId) { Plate = "T1", Payload = 9 });
            seed.Add(new Ticket(ticketId) { Car = truckId });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();

        var ticket = (await session.Get<Ticket, Guid>(api, ticketId))!;

        await Assert
            .That(async () => await session.Initialize(api, ticket, TicketCar))
            .Throws<WrongClassException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARootCollectionHoldsEverySubtypeAndASubtypeCollectionOnlyItsOwn(
        SessionApi api
    )
    {
        var factory = await FactoryAsync();
        var garageId = Guid.NewGuid();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var garage = new Garage(garageId);

            var car = new Car(carId)
            {
                Plate = "C",
                GarageId = garageId,
                Showroom = garage,
            };

            garage.Vehicles.Add(car);
            garage.Vehicles.Add(new Truck(truckId) { Plate = "T", GarageId = garageId });
            garage.Showroom.Add(car);
            seed.Add(garage);
            await seed.Flush(api);
        }

        // A sibling row that carries the subtype collection's key is not one of its members.
        await ExecuteAsync(
            $"UPDATE tph_fleet.vehicles SET showroom_id = '{garageId}' WHERE id = '{truckId}'"
        );

        await using var session = factory.OpenSession();

        var loaded = (await session.Get<Garage, Guid>(api, garageId))!;

        await session.Initialize(api, loaded, GarageShowroom);
        await session.Initialize(api, loaded, GarageVehicles);

        await Assert.That(Ids(loaded.Showroom)).IsEqualTo(Ids(carId));
        await Assert.That(Ids(loaded.Vehicles)).IsEqualTo(Ids(carId, truckId));

        await Assert
            .That(loaded.Vehicles.Single(vehicle => vehicle.Id == carId))
            .IsSameReferenceAs(loaded.Showroom[0]);

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeCollectionLoadsInABatchAndThroughFetch(SessionApi api)
    {
        var factory = await FactoryAsync();
        var garageIds = new[] { Guid.NewGuid(), Guid.NewGuid() };

        await using (var seed = factory.OpenSession())
        {
            foreach (var garageId in garageIds)
            {
                var garage = new Garage(garageId);

                garage.Showroom.Add(new Car(Guid.NewGuid()) { Plate = "S", Showroom = garage });
                seed.Add(garage);
            }

            await seed.Flush(api);
        }

        await using (var batched = factory.OpenSession())
        {
            var first = (await batched.Get<Garage, Guid>(api, garageIds[0]))!;
            var second = (await batched.Get<Garage, Guid>(api, garageIds[1]))!;

            await batched.Initialize(api, [first, second], GarageShowroom);

            await Assert.That(first.Showroom.Count).IsEqualTo(1);
            await Assert.That(second.Showroom.Count).IsEqualTo(1);
        }

        await using var fetching = factory.OpenSession();

        var criteria = fetching.Query<Garage>().Fetch(GarageShowroom);
        var garages = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert
            .That(
                garages.Count(garage => garageIds.Contains(garage.Id) && garage.Showroom.Count == 1)
            )
            .IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CollectionsOfASubtypeAreWrittenBesideASiblingThatHasNone(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId)
            {
                Plate = "C",
                Tags = ["red"],
                Features = ["abs"],
            };

            car.Trips.Add(new Trip(Guid.NewGuid()) { CarId = carId, Kilometres = 10 });
            seed.Add(car);
            seed.Add(new Truck(truckId) { Plate = "T", Tags = ["big"] });
            await seed.Flush(api);
        }

        await using (var session = factory.OpenSession())
        {
            var truck = (await session.Get<Vehicle, Guid>(api, truckId))!;
            var car = (await session.Get<Car, Guid>(api, carId))!;

            await session.Initialize(api, car, CarTrips);
            await session.Initialize(api, car.Features);
            await session.Initialize(api, car.Tags);
            await session.Initialize(api, truck.Tags);

            await Assert.That(session.IsDirty()).IsFalse();

            car.Features.Add("esp");

            await Assert.That(session.IsDirty()).IsTrue();

            await session.Flush(api);

            await Assert.That(car.Version).IsEqualTo(2);
            await Assert.That(truck.Version).IsEqualTo(1);
            await Assert.That(session.IsDirty()).IsFalse();

            session.Evict(truck);
            session.Evict(car);

            await Assert.That(session.Contains(car)).IsFalse();
            await Assert.That(session.Contains(car.Trips[0])).IsFalse();
            await Assert.That(session.IsDirty()).IsFalse();
        }

        await using var cleared = factory.OpenSession();

        _ = await cleared.Get<Vehicle, Guid>(api, truckId);
        _ = await cleared.Get<Vehicle, Guid>(api, carId);
        cleared.Clear();

        await Assert.That(cleared.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningSubtypeCollectionWritesItsKeyAndASiblingInsertsWithoutOne(
        SessionApi api
    )
    {
        var factory = await FactoryAsync();
        var depotId = Guid.NewGuid();
        var trailerId = Guid.NewGuid();
        var carId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var depot = new Depot(depotId);

            depot.Trailers.Add(new Trailer(trailerId) { Plate = "T" });
            seed.Add(depot);
            seed.Add(new Car(carId) { Plate = "C" });
            await seed.Flush(api);
        }

        await Assert.That(await DepotOfAsync(trailerId)).IsEqualTo(depotId);
        await Assert.That(await DepotOfAsync(carId)).IsNull();

        await using var session = factory.OpenSession();

        var loaded = (await session.Get<Depot, Guid>(api, depotId))!;
        var car = (await session.Get<Car, Guid>(api, carId))!;

        await session.Initialize(api, loaded, DepotTrailers);
        await Assert.That(Ids(loaded.Trailers)).IsEqualTo(Ids(trailerId));

        car.Plate = "C2";
        await session.Flush(api);

        await Assert.That(car.Version).IsEqualTo(2);
    }

    private static string Ids(params IEnumerable<Guid> ids) => string.Join(",", ids.Order());

    private static string Ids(IEnumerable<IVersionedRow<Guid>> rows) =>
        Ids(rows.Select(row => row.Id));

    private async Task<SessionFactory> FactoryAsync()
    {
        var gate = SchemaGates.GetOrCreateValue(database);

        await gate.Lock.WaitAsync();

        try
        {
            if (!gate.Ready)
            {
                await ExecuteAsync(FleetSchema.Ddl);
                await ExecuteAsync(ContractSchema.Ddl);

                gate.Arrays = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
                    .EnableArrays()
                    .Build();

                gate.Ready = true;
            }
        }
        finally
        {
            gate.Lock.Release();
        }

        return SessionFactory.Create(NpgsqlProvider.Create(gate.Arrays), FleetSchema.Register);
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid?> DepotOfAsync(Guid vehicleId)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT depot_id FROM tph_fleet.vehicles WHERE id = '{vehicleId}'"
        );

        return await command.ExecuteScalarAsync() as Guid?;
    }

    private sealed class SchemaGate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public bool Ready { get; set; }

        /// <summary>A data source that binds the array keys of batch and fetch loads.</summary>
        public NpgsqlDataSource Arrays { get; set; } = null!;
    }
}
