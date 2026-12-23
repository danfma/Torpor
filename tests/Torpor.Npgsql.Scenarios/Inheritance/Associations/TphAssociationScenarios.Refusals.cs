using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Schema;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>Catalogs over a hierarchy that the session factory refuses.</summary>
public abstract partial class TphAssociationScenarios
{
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
            .That(() => Compile(static catalog => RegisterFleet<SharedKeyMap>(catalog)))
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
    public async Task AKeyOnlyReferenceOfASiblingDoesNotRefuseAKeyOwningCollection()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<CarDepotKeyMap, GarageMap>(catalog, Filters.Default)
                )
            )
            .ThrowsNothing();
    }

    [Test]
    public async Task ACollectionWhoseKeyOnlyWriterOnlyASiblingDeclaresIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<CarGarageKeyMap, SiblingKeyMap>(catalog, Filters.Default)
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Trucks");
    }

    [Test]
    public async Task AKeyOnlyReferenceOfAnUnregisteredSubtypeIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    catalog.Add<
                        TablePersistence<Vehicle, Guid, LoneCarKeyMap>,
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
    public async Task AKeyOnlyReferenceDeclaredOutsideTheHierarchyIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<StrangerKeyMap, GarageMap>(catalog, Filters.Default)
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("not the entity or one of its registered subclasses");
    }

    [Test]
    public async Task AKeyOnlyReferenceOverASubtypeColumnMustNameItsDeclaringType()
    {
        await FactoryAsync();

        var failure = await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<UndeclaredKeyMap, GarageMap>(catalog, Filters.Default)
                )
            )
            .Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("showroom_id");
        await Assert.That(failure.Message).Contains("Pass the declaring type");
        await Assert.That(failure.Message).DoesNotContain("TORP0166");
    }

    [Test]
    public async Task AKeyOnlyReferenceTheRootDeclaresOverASubtypeColumnIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<RootDeclaredKeyMap, GarageMap>(catalog, Filters.Default)
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("showroom_id")
            .And.WithMessageContaining("every row");
    }

    [Test]
    public async Task AReferenceTheRootDeclaresOverASubtypeColumnIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<RootDeclaredReferenceMap, GarageMap>(catalog, Filters.Default)
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("showroom_id")
            .And.WithMessageContaining("every row");
    }

    [Test]
    public async Task ValidateSchemaRefusesAnOwnerKeyColumnThatASiblingCannotOmit()
    {
        await FactoryAsync();

        // The table outlives the test, so a repeat starts from the default this one adds below.
        await ExecuteAsync(
            "ALTER TABLE tph_fleet.strict_vehicles ALTER COLUMN depot_id DROP DEFAULT"
        );

        var factory = Compile(static catalog =>
            RegisterFleet<StrictVehicleMap, GarageMap>(catalog, Filters.Default)
        );

        var failure = await Assert
            .That(() => factory.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        var mismatch = failure!.Mismatches.Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.UnmappedRequiredColumn);
        await Assert.That(mismatch.Column).IsEqualTo("depot_id");
        await Assert.That(mismatch.Message).Contains("Depot.Trailers");
        await Assert.That(mismatch.Message).Contains("must be nullable or have a default");
        await Assert.That(mismatch.Message).DoesNotContain("another subtype");

        // A default is what a sibling's insert needs, as a nullable column is.
        await ExecuteAsync(
            "ALTER TABLE tph_fleet.strict_vehicles ALTER COLUMN depot_id SET DEFAULT gen_random_uuid()"
        );

        await factory.ValidateSchemaAsync();
    }

    [Test]
    public async Task ACycleBetweenSubtypesNamesTheDeclaringTypeAndTheTarget()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                {
                    catalog.Add<
                        TablePersistence<Vehicle, Guid, CarTruckKeyMap>,
                        Vehicle,
                        Guid,
                        TableSnapshot
                    >();

                    catalog.AddSubclass<Vehicle, Car>(Filters.Default.Car);
                    catalog.AddSubclass<Vehicle, Truck>(Filters.Default.Truck);
                })
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Car references")
            .And.WithMessageContaining("Associations.Truck");
    }

    [Test]
    public async Task SiblingSubtypesThatShareADiscriminatorValueAreRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    RegisterFleet<VehicleMap, GarageMap>(
                        catalog,
                        Filters.Default with
                        {
                            Truck = DiscriminatorFilter.Of("truck", "car"),
                        }
                    )
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("share a discriminator value");
    }

    [Test]
    public async Task AParentFilterThatMissesAValueOfItsSubtypeIsRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() =>
                Compile(static catalog =>
                    ContractSchema.Register(catalog, DiscriminatorFilter.Of("lease"))
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not list every discriminator value");
    }

    [Test]
    public async Task SubtypesThatCannotShareAnOwnerMayLoadByTheSameColumn()
    {
        await FactoryAsync();

        await Assert
            .That(() => Compile(static catalog => RegisterTrips<CarAndTruckTripsMap>(catalog)))
            .ThrowsNothing();
    }

    [Test]
    public async Task ARootAndASubtypeThatDeclareCollectionsOfTheSameRowsAreRefused()
    {
        await FactoryAsync();

        await Assert
            .That(() => Compile(static catalog => RegisterTrips<VehicleAndCarTripsMap>(catalog)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("both would hold the same rows");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FiltersOfOneHierarchyThatBindDifferentTypesAreRefused(bool nativeEnum)
    {
        await FactoryAsync();

        var filters = nativeEnum
            ? Filters.Default with
            {
                Truck = DiscriminatorFilter.NativeEnum("vehicle_kind", "truck"),
            }
            : new Filters(DiscriminatorFilter.Of(1), DiscriminatorFilter.Of(1L));

        await Assert
            .That(() => Compile(catalog => RegisterFleet<VehicleMap, GarageMap>(catalog, filters)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("different types");
    }

    private static void RegisterTrips<TVehicleMap>(MappingCatalog catalog)
        where TVehicleMap : ITableMap<Vehicle, Guid>
    {
        catalog.Add<TablePersistence<Vehicle, Guid, TVehicleMap>, Vehicle, Guid, TableSnapshot>();
        catalog.AddSubclass<Vehicle, Car>(Filters.Default.Car);
        catalog.AddSubclass<Vehicle, Truck>(Filters.Default.Truck);
        catalog.Add<TablePersistence<Trip, Guid, VehicleTripMap>, Trip, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Garage, Guid, GarageMap>, Garage, Guid, TableSnapshot>();
    }

    private static void RegisterSecondKeyOwner(MappingCatalog catalog)
    {
        RegisterFleet<GarageMap>(catalog);
        catalog.Add<TablePersistence<Yard, Guid, SecondKeyOwnerMap>, Yard, Guid, TableSnapshot>();
    }

    private static void RegisterFleet<TGarageMap>(MappingCatalog catalog)
        where TGarageMap : ITableMap<Garage, Guid> =>
        RegisterFleet<VehicleMap, TGarageMap>(catalog, Filters.Default);

    private static void RegisterFleet<TVehicleMap, TGarageMap>(
        MappingCatalog catalog,
        Filters filters
    )
        where TVehicleMap : ITableMap<Vehicle, Guid>
        where TGarageMap : ITableMap<Garage, Guid>
    {
        catalog.Add<TablePersistence<Vehicle, Guid, TVehicleMap>, Vehicle, Guid, TableSnapshot>();

        catalog.AddSubclass<Vehicle, Car>(filters.Car);
        catalog.AddSubclass<Vehicle, Truck>(filters.Truck);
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

    private sealed record Filters(DiscriminatorFilter Car, DiscriminatorFilter Truck)
    {
        public static Filters Default { get; } =
            new(DiscriminatorFilter.Of("car"), DiscriminatorFilter.Of("truck"));
    }
}
