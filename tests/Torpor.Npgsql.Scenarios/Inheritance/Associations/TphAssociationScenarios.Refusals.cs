using System;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>Catalogs over a hierarchy that the session factory refuses.</summary>
public abstract partial class TphAssociationScenarios
{
    [Test]
    public async Task ASubtypeCollectionWithoutADiscriminatorFilterIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() => Compile(static catalog => RegisterFleet(catalog, filtered: false)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("DiscriminatorFilter");
    }

    [Test]
    public async Task AnAssociationOfAnUnregisteredSubtypeIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    catalog.Add<
                        TablePersistence<Vehicle, Guid, VehicleMap>,
                        Vehicle,
                        Guid,
                        TableSnapshot
                    >()
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("AddSubclass");
    }

    private static void RegisterFleet(MappingCatalog catalog, bool filtered)
    {
        catalog.Add<TablePersistence<Vehicle, Guid, VehicleMap>, Vehicle, Guid, TableSnapshot>();

        if (filtered)
        {
            catalog.AddSubclass<Vehicle, Car>(DiscriminatorFilter.Of("car"));
        }
        else
        {
            catalog.AddSubclass<Vehicle, Car>();
        }

        catalog.AddSubclass<Vehicle, Truck>(DiscriminatorFilter.Of("truck"));
        catalog.AddSubclass<Vehicle, Trailer>(DiscriminatorFilter.Of("trailer"));
        catalog.Add<TablePersistence<Trip, Guid, TripMap>, Trip, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Garage, Guid, GarageMap>, Garage, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Depot, Guid, DepotMap>, Depot, Guid, TableSnapshot>();
    }

    private SessionFactory Compile(Action<MappingCatalog> register) =>
        SessionFactory.Create(
            NpgsqlProvider.Create(SchemaGates.GetOrCreateValue(database).Arrays),
            register
        );
}
