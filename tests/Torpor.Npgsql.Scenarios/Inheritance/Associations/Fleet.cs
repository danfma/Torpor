using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

// A hierarchy (Vehicle: Car, Truck, Trailer) with its owners and referrers (ADR-0034, Slice 5).

internal abstract class Vehicle(Guid id) : IVersionedRow<Guid>, IIdentified<Guid>
{
    private IList<string> _tags = [];

    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;

    public string Plate { get; set; } = "";

    /// <summary>The key of the garage whose <c>Vehicles</c> holds this one.</summary>
    public Guid? GarageId { get; set; }

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }

    internal ref IList<string> TagsField => ref _tags;
}

internal sealed class Car(Guid id) : Vehicle(id)
{
    private IList<Trip> _trips = [];
    private IList<string> _features = [];

    public int Seats { get; set; }

    /// <summary>A reference only cars declare, inverse of <c>Garage.Showroom</c>.</summary>
    public Reference<Garage, Guid> Showroom { get; set; }

    public IList<Trip> Trips
    {
        get => _trips;
        set => _trips = value;
    }

    public IList<string> Features
    {
        get => _features;
        set => _features = value;
    }

    internal ref IList<Trip> TripsField => ref _trips;

    internal ref IList<string> FeaturesField => ref _features;
}

internal sealed class Truck(Guid id) : Vehicle(id)
{
    public int Payload { get; set; }
}

/// <summary>A subtype a depot owns, so a row of it cannot exist without one.</summary>
internal sealed class Trailer(Guid id) : Vehicle(id)
{
    public int Axles { get; set; }
}

/// <summary>A flat child of a collection only cars declare.</summary>
internal sealed class Trip(Guid id) : IVersionedRow<Guid>
{
    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;

    public Guid? CarId { get; set; }

    public int Kilometres { get; set; }
}

internal sealed class Garage(Guid id) : IVersionedRow<Guid>, IIdentified<Guid>
{
    private IList<Vehicle> _vehicles = [];
    private IList<Car> _showroom = [];
    private IList<Truck> _trucks = [];

    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;

    public IList<Vehicle> Vehicles
    {
        get => _vehicles;
        set => _vehicles = value;
    }

    public IList<Car> Showroom
    {
        get => _showroom;
        set => _showroom = value;
    }

    /// <summary>A second sibling collection, mapped only by <see cref="SiblingKeyMap"/>.</summary>
    public IList<Truck> Trucks
    {
        get => _trucks;
        set => _trucks = value;
    }

    internal ref IList<Truck> TrucksField => ref _trucks;

    internal ref IList<Vehicle> VehiclesField => ref _vehicles;

    internal ref IList<Car> ShowroomField => ref _showroom;
}

/// <summary>Owns trailers by a key its member knows nothing about (ADR-0019).</summary>
internal sealed class Depot(Guid id) : IVersionedRow<Guid>
{
    private IList<Trailer> _trailers = [];

    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;

    public IList<Trailer> Trailers
    {
        get => _trailers;
        set => _trailers = value;
    }

    internal ref IList<Trailer> TrailersField => ref _trailers;
}

/// <summary>References one row by its root and by its subtype.</summary>
internal sealed class Ticket(Guid id) : IVersionedRow<Guid>
{
    public Guid Id { get; } = id;

    public int Version { get; set; } = 1;

    public Reference<Vehicle, Guid> Vehicle { get; set; }

    public Reference<Car, Guid> Car { get; set; }
}
