using System;
using System.Text.Json.Serialization;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

public enum AssetRole
{
    WebServer,
    DatabaseServer,
}

public readonly record struct AssetCost(decimal Value);

public record struct Dimensions(int Width, int? Height);

public sealed record AssetSpec(string Vendor, int Cores);

[JsonSerializable(typeof(AssetSpec))]
public sealed partial class AssetJsonContext : JsonSerializerContext;

public sealed class AssetCostConverter : IValueConverter<AssetCost, decimal>
{
    public static decimal ToProvider(AssetCost value) => value.Value;

    public static AssetCost FromProvider(decimal value) => new(value);
}

/// <summary>An abstract root with an abstract intermediate, siblings and a subtype of a concrete type.</summary>
public abstract class Asset
{
    private Guid _id;
    private int _version;
    private string _name = "";
    private AssetCost _cost;

    protected Asset() { }

    protected Asset(Guid id, string name, decimal cost)
    {
        _id = id;
        _name = name;
        _cost = new AssetCost(cost);
        _version = 1;
    }

    public Guid Id => _id;

    public int Version => _version;

    public string Name
    {
        get => _name;
        set => _name = value;
    }

    public AssetCost Cost
    {
        get => _cost;
        set => _cost = value;
    }
}

public abstract class Equipment : Asset
{
    private string _serial = "";

    protected Equipment() { }

    protected Equipment(Guid id, string name, decimal cost, string serial)
        : base(id, name, cost) => _serial = serial;

    public string Serial => _serial;
}

public class Laptop : Equipment
{
    private string _code = "";
    private Dimensions _size;

    protected Laptop() { }

    public Laptop(Guid id, string name, string code, Dimensions size)
        : base(id, name, 1500.00m, $"SN-{code}")
    {
        _code = code;
        _size = size;
    }

    public string Code
    {
        get => _code;
        set => _code = value;
    }

    public Dimensions Size
    {
        get => _size;
        set => _size = value;
    }
}

public sealed class RuggedLaptop : Laptop
{
    private int _rating;

    private RuggedLaptop() { }

    public RuggedLaptop(Guid id, string name, string code, int rating)
        : base(id, name, code, new Dimensions(40, 5)) => _rating = rating;

    public int Rating
    {
        get => _rating;
        set => _rating = value;
    }
}

/// <summary>A CLR subclass of a mapped concrete class that no mapping covers.</summary>
public sealed class UnmappedLaptop(Guid id)
    : Laptop(id, "unmapped", "U-1", new Dimensions(1, null));

public sealed class Server : Equipment
{
    // The same field name as Laptop's, over another column.
    private string _code = "";
    private AssetRole _role;
    private AssetSpec _spec = new("", 0);
    private AssetCost? _salvage;

    private Server() { }

    public Server(Guid id, string name, string code, AssetRole role, AssetSpec spec)
        : base(id, name, 9000.00m, $"SN-{code}")
    {
        _code = code;
        _role = role;
        _spec = spec;
    }

    public string Code
    {
        get => _code;
        set => _code = value;
    }

    public AssetRole Role
    {
        get => _role;
        set => _role = value;
    }

    public AssetSpec Spec
    {
        get => _spec;
        set => _spec = value;
    }

    public AssetCost? Salvage
    {
        get => _salvage;
        set => _salvage = value;
    }
}

public sealed class SoftwareLicense : Asset
{
    private int? _seats;

    private SoftwareLicense() { }

    public SoftwareLicense(Guid id, string name, int? seats)
        : base(id, name, 250.00m) => _seats = seats;

    public int? Seats
    {
        get => _seats;
        set => _seats = value;
    }
}

public sealed class AssetMapping : ClassMapping<Asset>
{
    public AssetMapping()
    {
        Schema("tph_gen");
        Table("assets");
        Id<Guid>("_id").Column("id");
        Version<int>("_version").Column("version");
        Discriminator<string>("asset_kind");
        Field<string>("_name").Column("name");
        Field<AssetCost>("_cost").Column("cost").ConvertedBy<AssetCostConverter, decimal>();
    }
}

public sealed class EquipmentMapping : SubclassMapping<Equipment>
{
    public EquipmentMapping()
    {
        Field<string>("_serial").Column("serial");
    }
}

public sealed class LaptopMapping : SubclassMapping<Laptop>
{
    public LaptopMapping()
    {
        DiscriminatorValue("laptop");
        Field<string>("_code").Column("laptop_code");

        Component<Dimensions>("_size", size =>
        {
            size.Property(value => value.Width).Column("width");
            size.Property(value => value.Height).Column("height");
        });
    }
}

public sealed class RuggedLaptopMapping : SubclassMapping<RuggedLaptop>
{
    public RuggedLaptopMapping()
    {
        DiscriminatorValue("rugged");
        Field<int>("_rating").Column("rating");
    }
}

public sealed class ServerMapping : SubclassMapping<Server>
{
    public ServerMapping()
    {
        DiscriminatorValue("server");
        Field<string>("_code").Column("server_code");
        Field<AssetRole>("_role").Column("role").AsString(EnumNaming.SnakeCase);
        Field<AssetSpec>("_spec").Column("spec").AsJsonb(AssetJsonContext.Default.AssetSpec);

        Field<AssetCost?>("_salvage")
            .Column("salvage")
            .ConvertedBy<AssetCostConverter, AssetCost, decimal>();
    }
}

public sealed class SoftwareLicenseMapping : SubclassMapping<SoftwareLicense>
{
    public SoftwareLicenseMapping()
    {
        DiscriminatorValue("license");
        Field<int?>("_seats").Column("seats");
    }
}
