using System;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>
/// A generated hierarchy, unlike the hand-written one of the runtime tests: a versioned root, a
/// subtype below the root, and one below an abstract subtype, whose columns it inherits.
/// </summary>
internal abstract class Freight
{
    private readonly Guid _id;
    private readonly int _revision;
    private readonly decimal _weight;

    protected Freight() { }

    protected Freight(Guid id, int revision, decimal weight)
    {
        _id = id;
        _revision = revision;
        _weight = weight;
    }
}

internal sealed class AirFreight : Freight
{
    private readonly string? _flight;
    private readonly int _legs;

    private AirFreight() { }

    public AirFreight(Guid id, int revision, decimal weight, string? flight, int legs)
        : base(id, revision, weight)
    {
        _flight = flight;
        _legs = legs;
    }
}

internal abstract class CarriedFreight : Freight
{
    private readonly string _carrier = "";

    protected CarriedFreight() { }

    protected CarriedFreight(Guid id, int revision, decimal weight, string carrier)
        : base(id, revision, weight) => _carrier = carrier;
}

internal sealed class SeaFreight : CarriedFreight
{
    private readonly string _vessel = "";
    private readonly int? _berth;

    public string Vessel => _vessel;

    public int? Berth => _berth;

    private SeaFreight() { }

    public SeaFreight(
        Guid id,
        int revision,
        decimal weight,
        string carrier,
        string vessel,
        int? berth
    )
        : base(id, revision, weight, carrier)
    {
        _vessel = vessel;
        _berth = berth;
    }
}

internal sealed class FreightMapping : ClassMapping<Freight>
{
    public FreightMapping()
    {
        Table("freights");
        Id<Guid>("_id").Column("id");
        Version<int>("_revision").Column("revision");
        Discriminator<string>("kind");
        Field<decimal>("_weight").Column("weight");
    }
}

internal sealed class AirFreightMapping : SubclassMapping<AirFreight>
{
    public AirFreightMapping()
    {
        DiscriminatorValue("air");
        Field<string?>("_flight").Column("flight");
        Field<int>("_legs").Column("legs");
    }
}

internal sealed class CarriedFreightMapping : SubclassMapping<CarriedFreight>
{
    public CarriedFreightMapping()
    {
        Field<string>("_carrier").Column("carrier");
    }
}

internal sealed class SeaFreightMapping : SubclassMapping<SeaFreight>
{
    public SeaFreightMapping()
    {
        DiscriminatorValue("sea");
        Field<string>("_vessel").Column("vessel");
        Field<int?>("_berth").Column("berth");
    }
}
