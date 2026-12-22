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
            .That(() =>
                Compile(static catalog => RegisterFleet<GarageMap>(catalog, filtered: false))
            )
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

    [Test]
    public async Task OneBackReferenceSharedByARootAndASubtypeCollectionIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog => RegisterFleet<SharedKeyMap>(catalog, filtered: true))
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("garage_id");
    }

    [Test]
    public async Task ASecondKeyOwningCollectionInOneHierarchyIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() => Compile(static catalog => RegisterSecondKeyOwner(catalog)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("one key-owning collection");
    }

    [Test]
    public async Task SiblingSubtypeCollectionsMayShareABackReference()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog => RegisterFleet<SiblingKeyMap>(catalog, filtered: true))
            )
            .ThrowsNothing();
    }

    private static void RegisterSecondKeyOwner(MappingCatalog catalog)
    {
        RegisterFleet<GarageMap>(catalog, filtered: true);
        catalog.Add<TablePersistence<Yard, Guid, SecondKeyOwnerMap>, Yard, Guid, TableSnapshot>();
    }

    private static void RegisterFleet<TGarageMap>(MappingCatalog catalog, bool filtered)
        where TGarageMap : ITableMap<Garage, Guid>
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
        catalog.Add<TablePersistence<Garage, Guid, TGarageMap>, Garage, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Depot, Guid, DepotMap>, Depot, Guid, TableSnapshot>();
    }

    private SessionFactory Compile(Action<MappingCatalog> register) =>
        SessionFactory.Create(
            NpgsqlProvider.Create(SchemaGates.GetOrCreateValue(database).Arrays),
            register
        );
}
