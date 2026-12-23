using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

// Other mappings over the fleet hierarchy, to probe what a session factory accepts.

internal sealed class Yard(Guid id) : IVersionedRow<Guid>
{
    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;
}

internal static class YardShape
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("yards"),
            ["id", "version"],
            ["id"],
            versionColumn: "version"
        );
}

/// <summary>A root and a subtype collection over one back-reference.</summary>
internal sealed class SharedKeyMap : ITableMap<Garage, Guid>
{
    public static EntityShape Shape => GarageMap.Shape;

    public static TableColumn<Garage>?[] Columns { get; } = [null, null];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Vehicle),
                    "garage_id",
                    Cascade.None,
                    "All",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Garage, Vehicle>(static _ => [])
                ),
                new OneToManyEdge(
                    typeof(Car),
                    "garage_id",
                    Cascade.None,
                    "Cars",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Garage, Car>(static _ => [])
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Garage)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Garage Create(int typeTag, Guid id) => new(id);
}

/// <summary>Two sibling subtype collections over one back-reference, which is accepted.</summary>
internal sealed class SiblingKeyMap : ITableMap<Garage, Guid>
{
    public static EntityShape Shape => GarageMap.Shape;

    public static TableColumn<Garage>?[] Columns { get; } = [null, null];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Truck),
                    "garage_id",
                    Cascade.None,
                    "Trucks",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Garage, Truck>(static garage => garage.TrucksField)
                ),
                new OneToManyEdge(
                    typeof(Car),
                    "garage_id",
                    Cascade.None,
                    "Cars",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Garage, Car>(static garage => garage.ShowroomField)
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Garage)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Garage Create(int typeTag, Guid id) => new(id);

    public static void AttachLoaders(Garage entity, AssociationLoaders loaders, EntityOrigin origin)
    {
        CollectionAttachment.Attach(
            ref entity.TrucksField,
            entity,
            loaders.Collection<Truck>(0),
            origin
        );

        CollectionAttachment.Attach(
            ref entity.ShowroomField,
            entity,
            loaders.Collection<Car>(1),
            origin
        );
    }
}

/// <summary>A second key-owning collection over the hierarchy the depot already owns.</summary>
internal sealed class SecondKeyOwnerMap : ITableMap<Yard, Guid>
{
    public static EntityShape Shape => YardShape.Shape;

    public static TableColumn<Yard>?[] Columns { get; } = [null, null];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Truck),
                    "yard_id",
                    Cascade.All,
                    "Trucks",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Yard, Truck>(static _ => []),
                    OwnsKey: true
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Yard)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Yard Create(int typeTag, Guid id) => new(id);
}

/// <summary>A key-only garage reference that only cars declare.</summary>
internal sealed class CarGarageKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                ManyToOneEdge.KeyOnly(typeof(Garage), "garage_id", typeof(Car)),
                VehicleMap.Associations.ManyToOne[1],
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A key-only reference of a subtype as the only association of the hierarchy.</summary>
internal sealed class LoneCarKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(typeof(Garage), "garage_id", typeof(Car)),
        ]);

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A key-only depot reference that only cars declare, beside a depot that owns trailers.</summary>
internal sealed class CarDepotKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                .. VehicleMap.Associations.ManyToOne,
                ManyToOneEdge.KeyOnly(typeof(Depot), "showroom_id", typeof(Car)),
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A key-only reference over a column of a subtype that does not say which type declares it.</summary>
internal sealed class UndeclaredKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                .. VehicleMap.Associations.ManyToOne,
                ManyToOneEdge.KeyOnly(typeof(Depot), "showroom_id"),
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A key-only reference over a column of a subtype that the root says it declares.</summary>
internal sealed class RootDeclaredKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                .. VehicleMap.Associations.ManyToOne,
                ManyToOneEdge.KeyOnly(typeof(Depot), "showroom_id", typeof(Vehicle)),
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A full reference of the root over a column of a subtype.</summary>
internal sealed class RootDeclaredReferenceMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                VehicleMap.Associations.ManyToOne[0],
                ManyToOneEdge.Reference(
                    typeof(Depot),
                    "showroom_id",
                    ReferenceField.For<Vehicle, Depot, Guid>(
                        static (Vehicle _, out Guid key) =>
                        {
                            key = default;

                            return false;
                        },
                        static (_, _) => { }
                    )
                ),
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>The vehicles of a table that rejects a vehicle without a depot.</summary>
internal sealed class StrictVehicleMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("strict_vehicles"),
            [
                .. Enumerable
                    .Range(0, VehicleMap.Shape.ColumnCount)
                    .Select(VehicleMap.Shape.ColumnAt),
            ],
            ["id"],
            versionColumn: "version",
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: false,
            mutable: true,
            rootColumnCount: 4,
            discriminatorOrdinal: 4
        );

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations => VehicleMap.Associations;

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>Contracts with no association, so that a portfolio may own the key of its leases.</summary>
internal sealed class OwnedContractMap : ITableMap<Contract, ContractId>
{
    public static int VersionOrdinal => ContractMap.VersionOrdinal;

    public static EntityShape Shape => ContractMap.Shape;

    public static TableColumn<Contract>?[] Columns => ContractMap.Columns;

    public static EntityAssociations Associations => EntityAssociations.None;

    public static Type[] ConcreteTypes => ContractMap.ConcreteTypes;

    public static string[] Kinds => ContractMap.Kinds;

    public static ContractId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => ContractMap.ReadId(reader, columns);

    public static void BindId(ContractId id, ParameterSink sink) => ContractMap.BindId(id, sink);

    public static Contract Create(int typeTag, ContractId id) => ContractMap.Create(typeTag, id);

    public static Guid TenantOf(Contract entity) => entity.TenantId;

    public static void SetTenant(Contract entity, Guid tenant) => entity.TenantId = tenant;
}

/// <summary>Owns leases by a composite key that shares the region with theirs (ADR-0026).</summary>
internal sealed class OwningPortfolioMap : ITableMap<Portfolio, ContractId>
{
    public static int VersionOrdinal => PortfolioMap.VersionOrdinal;

    public static EntityShape Shape => PortfolioMap.Shape;

    public static TableColumn<Portfolio>?[] Columns => PortfolioMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Lease),
                    KeyColumns.Of("region", "owner_number"),
                    Cascade.All | Cascade.DeleteOrphans,
                    "Leases",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Portfolio, Lease>(static owner => owner.LeasesField),
                    OwnsKey: true
                ),
            ]
        );

    public static Type[] ConcreteTypes => PortfolioMap.ConcreteTypes;

    public static ContractId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => PortfolioMap.ReadId(reader, columns);

    public static void BindId(ContractId id, ParameterSink sink) => PortfolioMap.BindId(id, sink);

    public static Portfolio Create(int typeTag, ContractId id) => PortfolioMap.Create(typeTag, id);

    public static Guid TenantOf(Portfolio entity) => entity.TenantId;

    public static void SetTenant(Portfolio entity, Guid tenant) => entity.TenantId = tenant;

    public static void AttachLoaders(
        Portfolio entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => PortfolioMap.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(Portfolio entity, CollectionCascade cascade) =>
        cascade.Visit(0, ref entity.LeasesField, entity.Id);
}

/// <summary>A reference from one subtype to another, which the hierarchy's one flush rank cannot order.</summary>
internal sealed class CarTruckKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(typeof(Truck), "showroom_id", typeof(Car)),
        ]);

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>A key-only reference declared by a type outside the hierarchy.</summary>
internal sealed class StrangerKeyMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                ManyToOneEdge.KeyOnly(typeof(Garage), "garage_id", typeof(Depot)),
                VehicleMap.Associations.ManyToOne[1],
            ],
            VehicleMap.Associations.OneToMany,
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>Cars and trucks each declare a collection of trips by one column.</summary>
internal sealed class CarAndTruckTripsMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            VehicleMap.Associations.ManyToOne,
            [
                .. VehicleMap.Associations.OneToMany,
                new OneToManyEdge(
                    typeof(Trip),
                    "car_id",
                    Cascade.None,
                    "OtherTrips",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Truck, Trip>(static _ => [])
                ),
            ],
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>Every vehicle and cars declare a collection of trips by one column.</summary>
internal sealed class VehicleAndCarTripsMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape => VehicleMap.Shape;

    public static TableColumn<Vehicle>?[] Columns => VehicleMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            VehicleMap.Associations.ManyToOne,
            [
                .. VehicleMap.Associations.OneToMany,
                new OneToManyEdge(
                    typeof(Trip),
                    "car_id",
                    Cascade.None,
                    "OtherTrips",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Vehicle, Trip>(static _ => [])
                ),
            ],
            VehicleMap.Associations.ElementCollections
        );

    public static Type[] ConcreteTypes => VehicleMap.ConcreteTypes;

    public static string[] Kinds => VehicleMap.Kinds;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => VehicleMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => VehicleMap.BindId(id, sink);

    public static Vehicle Create(int typeTag, Guid id) => VehicleMap.Create(typeTag, id);
}

/// <summary>Trips that reference any vehicle, so every subtype may hold them.</summary>
internal sealed class VehicleTripMap : ITableMap<Trip, Guid>
{
    public static EntityShape Shape => TripMap.Shape;

    public static TableColumn<Trip>?[] Columns => TripMap.Columns;

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(Vehicle), "car_id")]);

    public static Type[] ConcreteTypes => TripMap.ConcreteTypes;

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => TripMap.ReadId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => TripMap.BindId(id, sink);

    public static Trip Create(int typeTag, Guid id) => TripMap.Create(typeTag, id);
}
