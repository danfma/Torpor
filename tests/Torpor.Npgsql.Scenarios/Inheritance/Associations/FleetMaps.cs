using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

internal static class FleetSchema
{
    public const string Name = "tph_fleet";

    public const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS tph_fleet;
        DROP TABLE IF EXISTS tph_fleet.garages, tph_fleet.depots, tph_fleet.vehicles,
            tph_fleet.trips, tph_fleet.tickets, tph_fleet.vehicle_tags, tph_fleet.car_features,
            tph_fleet.strict_vehicles;
        CREATE TABLE tph_fleet.garages (id uuid PRIMARY KEY, version int NOT NULL);
        CREATE TABLE tph_fleet.depots (id uuid PRIMARY KEY, version int NOT NULL);
        CREATE TABLE tph_fleet.vehicles (
            id uuid PRIMARY KEY, version int NOT NULL, garage_id uuid, plate text NOT NULL,
            kind text NOT NULL, seats int, showroom_id uuid, payload int, axles int,
            depot_id uuid);
        CREATE TABLE tph_fleet.strict_vehicles (
            id uuid PRIMARY KEY, version int NOT NULL, garage_id uuid, plate text NOT NULL,
            kind text NOT NULL, seats int, showroom_id uuid, payload int, axles int,
            depot_id uuid NOT NULL);
        CREATE TABLE tph_fleet.trips (
            id uuid PRIMARY KEY, version int NOT NULL, car_id uuid, kilometres int NOT NULL);
        CREATE TABLE tph_fleet.tickets (
            id uuid PRIMARY KEY, version int NOT NULL, vehicle_id uuid, car_id uuid);
        CREATE TABLE tph_fleet.vehicle_tags (vehicle_id uuid NOT NULL, tag text NOT NULL);
        CREATE TABLE tph_fleet.car_features (car_id uuid NOT NULL, feature text NOT NULL);
        """;

    public static TableName Table(string name) => TableName.From(Name, name);

    public static void Register(MappingCatalog catalog)
    {
        catalog.Add<TablePersistence<Vehicle, Guid, VehicleMap>, Vehicle, Guid, TableSnapshot>();
        catalog.AddSubclass<Vehicle, Car>(DiscriminatorFilter.Of("car"));
        catalog.AddSubclass<Vehicle, Truck>(DiscriminatorFilter.Of("truck"));
        catalog.AddSubclass<Vehicle, Trailer>(DiscriminatorFilter.Of("trailer"));
        catalog.Add<TablePersistence<Trip, Guid, TripMap>, Trip, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Garage, Guid, GarageMap>, Garage, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Depot, Guid, DepotMap>, Depot, Guid, TableSnapshot>();
        catalog.Add<TablePersistence<Ticket, Guid, TicketMap>, Ticket, Guid, TableSnapshot>();
    }

    internal static Guid GuidId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

    internal static ElementCollectionEdge<TOwner, string> Strings<TOwner>(
        string table,
        string key,
        string column,
        string collection,
        Func<TOwner, IList<string>> read
    )
        where TOwner : class =>
        new(
            Table(table),
            KeyColumns.Of(key),
            [new ColumnDefinition(column, typeof(string), isNullable: false)],
            collection,
            BatchSize.From(10),
            read,
            static (reader, ordinals) => reader.GetString(ordinals[0]),
            static (value, sink) => sink.Add(value)
        );
}

internal sealed class VehicleMap : ITableMap<Vehicle, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("vehicles"),
            [
                "id",
                "version",
                "garage_id",
                "plate",
                "kind",
                "seats",
                "showroom_id",
                "payload",
                "axles",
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

    public static TableColumn<Vehicle>?[] Columns { get; } =
    [
        null,
        null,
        TableColumns.OptionalKey<Vehicle, Vehicle>(
            "garage_id",
            static vehicle => vehicle.GarageId,
            static (vehicle, key) => vehicle.GarageId = key
        ),
        TableColumns.Value<Vehicle, Vehicle, string>(
            "plate",
            static vehicle => vehicle.Plate,
            static (vehicle, plate) => vehicle.Plate = plate
        ),
        null,
        TableColumns.Value<Vehicle, Car, int>(
            "seats",
            static car => car.Seats,
            static (car, seats) => car.Seats = seats
        ),
        TableColumns.Reference<Vehicle, Car, Garage>(
            "showroom_id",
            static car => car.Showroom,
            static (car, showroom) => car.Showroom = showroom
        ),
        TableColumns.Value<Vehicle, Truck, int>(
            "payload",
            static truck => truck.Payload,
            static (truck, payload) => truck.Payload = payload
        ),
        TableColumns.Value<Vehicle, Trailer, int>(
            "axles",
            static trailer => trailer.Axles,
            static (trailer, axles) => trailer.Axles = axles
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [
                ManyToOneEdge.KeyOnly(typeof(Garage), "garage_id"),
                ManyToOneEdge.Reference(
                    typeof(Garage),
                    "showroom_id",
                    ReferenceField.For<Car, Garage, Guid>(
                        static (Car car, out Guid key) =>
                        {
                            key = car.Showroom.HasValue ? car.Showroom.Key : default;

                            return car.Showroom.HasValue && !car.Showroom.IsLoaded;
                        },
                        static (car, garage) => car.Showroom = garage
                    )
                ),
            ],
            [
                new OneToManyEdge(
                    typeof(Trip),
                    "car_id",
                    Cascade.All,
                    "Trips",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Car, Trip>(static car => car.TripsField)
                ),
            ],
            [
                FleetSchema.Strings<Vehicle>(
                    "vehicle_tags",
                    "vehicle_id",
                    "tag",
                    "Tags",
                    static vehicle => vehicle.TagsField
                ),
                FleetSchema.Strings<Car>(
                    "car_features",
                    "car_id",
                    "feature",
                    "Features",
                    static car => car.FeaturesField
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Car), typeof(Truck), typeof(Trailer)];

    public static string[] Kinds { get; } = ["car", "truck", "trailer"];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Vehicle Create(int typeTag, Guid id) =>
        typeTag switch
        {
            0 => new Car(id),
            1 => new Truck(id),
            _ => new Trailer(id),
        };

    public static void AttachLoaders(
        Vehicle entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    )
    {
        CollectionAttachment.AttachElement(
            ref entity.TagsField,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );

        if (entity is Car car)
        {
            CollectionAttachment.Attach(
                ref car.TripsField,
                car,
                loaders.Collection<Trip>(0),
                origin
            );

            CollectionAttachment.AttachElement(
                ref car.FeaturesField,
                car,
                loaders.ElementCollection<string>(1),
                origin
            );
        }
    }

    public static void CascadeCollections(Vehicle entity, CollectionCascade cascade)
    {
        cascade.VisitElement(0, ref entity.TagsField, entity.Id);

        if (entity is Car car)
        {
            cascade.Visit(0, ref car.TripsField, car.Id, static trip =>
                trip.CarId is { } owner ? new BackReference<Guid>(owner) : default
            );

            cascade.VisitElement(1, ref car.FeaturesField, car.Id);
        }
    }
}

internal sealed class TripMap : ITableMap<Trip, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("trips"),
            ["id", "version", "car_id", "kilometres"],
            ["id"],
            versionColumn: "version"
        );

    public static TableColumn<Trip>?[] Columns { get; } =
    [
        null,
        null,
        TableColumns.OptionalKey<Trip, Trip>(
            "car_id",
            static trip => trip.CarId,
            static (trip, key) => trip.CarId = key
        ),
        TableColumns.Value<Trip, Trip, int>(
            "kilometres",
            static trip => trip.Kilometres,
            static (trip, kilometres) => trip.Kilometres = kilometres
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(Car), "car_id")]);

    public static Type[] ConcreteTypes { get; } = [typeof(Trip)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Trip Create(int typeTag, Guid id) => new(id);
}

internal sealed class GarageMap : ITableMap<Garage, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("garages"),
            ["id", "version"],
            ["id"],
            versionColumn: "version"
        );

    public static TableColumn<Garage>?[] Columns { get; } = [null, null];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Vehicle),
                    "garage_id",
                    Cascade.All,
                    "Vehicles",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Garage, Vehicle>(static garage =>
                        garage.VehiclesField
                    )
                ),
                new OneToManyEdge(
                    typeof(Car),
                    "showroom_id",
                    Cascade.All,
                    "Showroom",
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
            ref entity.VehiclesField,
            entity,
            loaders.Collection<Vehicle>(0),
            origin
        );

        CollectionAttachment.Attach(
            ref entity.ShowroomField,
            entity,
            loaders.Collection<Car>(1),
            origin
        );
    }

    public static void CascadeCollections(Garage entity, CollectionCascade cascade)
    {
        cascade.Visit(0, ref entity.VehiclesField, entity.Id, static vehicle =>
            vehicle.GarageId is { } owner ? new BackReference<Guid>(owner) : default
        );

        cascade.Visit(1, ref entity.ShowroomField, entity.Id, static car =>
            car.Showroom.HasValue ? new BackReference<Guid>(car.Showroom.Key) : default
        );
    }
}

internal sealed class DepotMap : ITableMap<Depot, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("depots"),
            ["id", "version"],
            ["id"],
            versionColumn: "version"
        );

    public static TableColumn<Depot>?[] Columns { get; } = [null, null];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Trailer),
                    "depot_id",
                    Cascade.All | Cascade.DeleteOrphans,
                    "Trailers",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Depot, Trailer>(static depot => depot.TrailersField),
                    OwnsKey: true
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Depot)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Depot Create(int typeTag, Guid id) => new(id);

    public static void AttachLoaders(
        Depot entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) =>
        CollectionAttachment.Attach(
            ref entity.TrailersField,
            entity,
            loaders.Collection<Trailer>(0),
            origin
        );

    public static void CascadeCollections(Depot entity, CollectionCascade cascade) =>
        cascade.Visit(0, ref entity.TrailersField, entity.Id);
}

internal sealed class TicketMap : ITableMap<Ticket, Guid>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(
            FleetSchema.Table("tickets"),
            ["id", "version", "vehicle_id", "car_id"],
            ["id"],
            versionColumn: "version"
        );

    public static TableColumn<Ticket>?[] Columns { get; } =
    [
        null,
        null,
        TableColumns.Reference<Ticket, Ticket, Vehicle>(
            "vehicle_id",
            static ticket => ticket.Vehicle,
            static (ticket, vehicle) => ticket.Vehicle = vehicle
        ),
        TableColumns.Reference<Ticket, Ticket, Car>(
            "car_id",
            static ticket => ticket.Car,
            static (ticket, car) => ticket.Car = car
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([
            ManyToOneEdge.Reference(
                typeof(Vehicle),
                "vehicle_id",
                ReferenceField.For<Ticket, Vehicle, Guid>(
                    static (Ticket ticket, out Guid key) =>
                    {
                        key = ticket.Vehicle.HasValue ? ticket.Vehicle.Key : default;

                        return ticket.Vehicle.HasValue && !ticket.Vehicle.IsLoaded;
                    },
                    static (ticket, vehicle) => ticket.Vehicle = vehicle
                )
            ),
            ManyToOneEdge.Reference(
                typeof(Car),
                "car_id",
                ReferenceField.For<Ticket, Car, Guid>(
                    static (Ticket ticket, out Guid key) =>
                    {
                        key = ticket.Car.HasValue ? ticket.Car.Key : default;

                        return ticket.Car.HasValue && !ticket.Car.IsLoaded;
                    },
                    static (ticket, car) => ticket.Car = car
                )
            ),
        ]);

    public static Type[] ConcreteTypes { get; } = [typeof(Ticket)];

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => FleetSchema.GuidId(reader, columns);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static Ticket Create(int typeTag, Guid id) => new(id);
}
