using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>The same associations through a stateless session (ADR-0033 and ADR-0034, §3.4).</summary>
public abstract partial class TphAssociationScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchOfASubtypeCollectionLeavesSiblingRowsOut(SessionApi api)
    {
        var factory = await FactoryAsync();
        var garageIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var carIds = new[] { Guid.NewGuid(), Guid.NewGuid() };

        await using (var seed = factory.OpenSession())
        {
            for (var index = 0; index < garageIds.Length; index++)
            {
                var garage = new Garage(garageIds[index]);
                var car = new Car(carIds[index]) { Plate = "C", Showroom = garage };

                garage.Showroom.Add(car);
                seed.Add(garage);
            }

            var truckId = Guid.NewGuid();

            seed.Add(new Truck(truckId) { Plate = "T" });
            await seed.Flush(api);

            // A sibling row that carries the subtype collection's key is not one of its members.
            await ExecuteAsync(
                $"UPDATE tph_fleet.vehicles SET showroom_id = '{garageIds[0]}' WHERE id = '{truckId}'"
            );
        }

        await using var session = factory.OpenStatelessSession();

        var one = session.Query<Garage>().Where(GarageId(garageIds[0])).Fetch(GarageShowroom);
        var single = api == SessionApi.Sync ? one.List() : await one.ListAsync();

        var both = session
            .Query<Garage>()
            .Where(GarageId(garageIds[0]) | GarageId(garageIds[1]))
            .Fetch(GarageShowroom);

        var batched = api == SessionApi.Sync ? both.List() : await both.ListAsync();

        await Assert.That(Ids(single.Single().Showroom)).IsEqualTo(Ids(carIds[0]));

        await Assert
            .That(Ids(batched.SelectMany(garage => garage.Showroom)))
            .IsEqualTo(Ids(carIds));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchOfASubtypeCollectionBindsKeyThenDiscriminatorThenTenant(
        SessionApi api
    )
    {
        var factory = await ContractFactoryAsync();
        var tenant = Guid.NewGuid();
        var portfolio = NewKey();
        var lease = NewKey();

        await using (var seed = factory.OpenSession(TenantIdentifier.From(tenant)))
        {
            seed.Add(new Portfolio(portfolio));
            await seed.Flush(api);
        }

        await InsertContractAsync(lease, tenant, "lease", portfolio);
        await InsertContractAsync(NewKey(), tenant, "loan", portfolio);
        await InsertContractAsync(NewKey(), Guid.NewGuid(), "lease", portfolio);

        await using var session = factory.OpenStatelessSession(TenantIdentifier.From(tenant));

        var query = session.Query<Portfolio>().Fetch(PortfolioLeases);
        var portfolios = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        await Assert
            .That(portfolios.Single(found => found.Id.Equals(portfolio)).Leases.Single().Id)
            .IsEqualTo(lease);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchOfAReferenceToASubtypeLoadsIt(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var car = new Car(carId) { Plate = "R", Seats = 4 };

            seed.Add(car);
            seed.Add(new Ticket(ticketId) { Vehicle = car, Car = car });
            await seed.Flush(api);
        }

        await using var session = factory.OpenStatelessSession();

        var query = session
            .Query<Ticket>()
            .Where(TicketId(ticketId))
            .Fetch(TicketCar)
            .Fetch(TicketVehicle);

        var ticket = (api == SessionApi.Sync ? query.List() : await query.ListAsync()).Single();

        await Assert.That(ticket.Car.Target.Seats).IsEqualTo(4);
        await Assert.That(ticket.Vehicle.Target).IsTypeOf<Car>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchOfASubtypeReferenceToASiblingRowThrowsWrongClass(
        SessionApi api
    )
    {
        var factory = await FactoryAsync();
        var truckId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new Truck(truckId) { Plate = "T" });
            seed.Add(new Ticket(ticketId) { Car = truckId });
            await seed.Flush(api);
        }

        await using var session = factory.OpenStatelessSession();

        var query = session.Query<Ticket>().Where(TicketId(ticketId)).Fetch(TicketCar);

        await Assert
            .That(async () => _ = api == SessionApi.Sync ? query.List() : await query.ListAsync())
            .Throws<WrongClassException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessSessionInsertsASiblingOfAnOwnedSubtype(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var truckId = Guid.NewGuid();
        var typedCarId = Guid.NewGuid();

        await using var session = factory.OpenStatelessSession();

        await session.Insert<Vehicle>(api, new Car(carId) { Plate = "C" });
        await session.Insert(api, new Car(typedCarId) { Plate = "C" });
        await session.InsertMultiple<Vehicle>(api, [new Truck(truckId) { Plate = "T" }]);

        foreach (var id in new[] { carId, truckId, typedCarId })
        {
            await Assert.That((await session.Get<Vehicle, Guid>(api, id))!.Id).IsEqualTo(id);
            await Assert.That(await DepotOfAsync(id)).IsNull();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessSessionRefusesToInsertTheChildOfAKeyOwningCollection(SessionApi api)
    {
        var factory = await FactoryAsync();
        var carId = Guid.NewGuid();
        var trailerId = Guid.NewGuid();

        await using var session = factory.OpenStatelessSession();

        await Assert
            .That(async () =>
                await session.Insert<Vehicle>(api, new Trailer(trailerId) { Plate = "T" })
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");

        await Assert
            .That(async () => await session.Insert(api, new Trailer(trailerId) { Plate = "T" }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");

        await Assert
            .That(async () =>
                await session.InsertMultiple<Vehicle>(
                    api,
                    [new Car(carId) { Plate = "C" }, new Trailer(trailerId) { Plate = "T" }]
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Trailer");

        // The refusal comes before any statement, so the sibling of the batch was not written.
        await Assert.That(await session.Get<Vehicle, Guid>(api, carId)).IsNull();
        await Assert.That(await session.Get<Vehicle, Guid>(api, trailerId)).IsNull();
    }

    private static Criterion<Garage> GarageId(Guid id) =>
        IdentifierCriteria.Eq<
            Garage,
            Guid,
            TableSnapshot,
            TablePersistence<Garage, Guid, GarageMap>
        >(id);

    private static Criterion<Ticket> TicketId(Guid id) =>
        IdentifierCriteria.Eq<
            Ticket,
            Guid,
            TableSnapshot,
            TablePersistence<Ticket, Guid, TicketMap>
        >(id);
}
