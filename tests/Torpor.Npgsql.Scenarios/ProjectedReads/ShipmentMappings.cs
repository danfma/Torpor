using System;
using System.Linq;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.ProjectedReads;

public readonly record struct ShipmentCode(string Value);

public enum ShipmentPriority
{
    Standard,
    Urgent,
}

public sealed record ShipmentSummary(
    ShipmentCode Code,
    ShipmentPriority Priority,
    ShipmentPriority Rank,
    string Label,
    string? Note,
    int? Kilos
);

public sealed record ShipmentRank(ShipmentPriority Rank);

public sealed class ShipmentCodeConverter : IValueConverter<ShipmentCode, string>
{
    static ShipmentCode IValueConverter<ShipmentCode, string>.FromProvider(string value) =>
        new(value);

    static string IValueConverter<ShipmentCode, string>.ToProvider(ShipmentCode value) =>
        value.Value;
}

/// <summary>A converter of a type the driver already knows: only the column's mapping applies it.</summary>
public sealed class BackwardsTextConverter : IValueConverter<string, string>
{
    static string IValueConverter<string, string>.FromProvider(string value) =>
        new(value.Reverse().ToArray());

    static string IValueConverter<string, string>.ToProvider(string value) =>
        new(value.Reverse().ToArray());
}

public class Shipment
{
    private readonly Guid _id;
    private readonly ShipmentCode _code;
    private readonly ShipmentPriority _priority;
    private readonly ShipmentPriority _rank;
    private readonly string _label = "";
    private readonly string? _note;
    private readonly int? _weight;

    protected Shipment() { }

    public Shipment(
        Guid id,
        ShipmentCode code,
        ShipmentPriority priority,
        string label,
        string? note = null,
        int? weight = null
    )
    {
        _id = id;
        _code = code;
        _priority = priority;
        _rank = priority;
        _label = label;
        _note = note;
        _weight = weight;
    }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public ShipmentCode Code => _code;

    public ShipmentPriority Priority => _priority;

    public ShipmentPriority Rank => _rank;

    public string Label => _label;

    public string? Note => _note;

    public int? Weight => _weight;
}

public sealed class AirShipment : Shipment
{
    private readonly string _flight = "";

    private AirShipment() { }

    public AirShipment(Guid id, ShipmentCode code, string flight)
        : base(id, code, ShipmentPriority.Urgent, "air") => _flight = flight;

    public string Flight => _flight;
}

public sealed class ShipmentMapping : ClassMapping<Shipment>
{
    public ShipmentMapping()
    {
        Table("projected_shipments");
        Id<Guid>("_id").Column("id");
        TenantId(shipment => shipment.Tenant);
        Discriminator<string>("kind");
        DiscriminatorValue("land");

        Field<ShipmentCode>("_code").Column("code").ConvertedBy<ShipmentCodeConverter, string>();

        Field<ShipmentPriority>("_priority").Column("priority").AsString();
        Field<ShipmentPriority>("_rank").Column("rank");
        Field<string>("_label").Column("label").ConvertedBy<BackwardsTextConverter, string>();
        Field<string?>("_note").Column("note");
        Field<int?>("_weight").Column("weight");
    }
}

public sealed class AirShipmentMapping : SubclassMapping<AirShipment>
{
    public AirShipmentMapping()
    {
        DiscriminatorValue("air");
        Field<string>("_flight").Column("flight");
    }
}
