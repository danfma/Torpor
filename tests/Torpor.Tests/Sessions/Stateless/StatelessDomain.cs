using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Sessions.Queries;
using Torpor.Sql;
using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// A versioned (counter) owner of a cascading collection, with a reference to a depot: the entity of
/// the stateless writes (ADR-0033).
/// </summary>
internal sealed class Crate : IIdentified<int>
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class; the
    // session replaces the list with its own bag there, so the field keeps the interface type.
#pragma warning disable CS0649, IDE0044, CA1859
    private int _version;
    private Reference<Depot, int> _depot;
    private IList<Slat> _slats = new List<Slat>();
#pragma warning restore CS0649, IDE0044, CA1859

    private Crate() { }

    public Crate(int id, string title)
    {
        Id = id;
        Title = title;
    }

    public int Id { get; private set; }

    public string Title { get; set; } = "";

    /// <summary>Gets or sets the version the instance carries, as the read that produced it left it.</summary>
    public int Version
    {
        get => _version;
        set => _version = value;
    }

    public IList<Slat> Slats => _slats;

    public Reference<Depot, int> Depot => _depot;

    public void Add(Slat slat)
    {
        _slats.Add(slat);
        slat.PlaceIn(this);
    }

    public void StoreIn(Depot depot) => _depot = depot;

    public void StoreAt(int depotId) => _depot = depotId;
}

/// <summary>A member of a <see cref="Crate"/>'s collection.</summary>
internal sealed class Slat
{
#pragma warning disable CS0649, IDE0044
    private Reference<Crate, int> _crate;
#pragma warning restore CS0649, IDE0044

    private Slat() { }

    public Slat(int id, string label)
    {
        Id = id;
        Label = label;
    }

    public int Id { get; private set; }

    public string Label { get; set; } = "";

    public Reference<Crate, int> Crate => _crate;

    public void PlaceIn(Crate crate) => _crate = crate;
}

/// <summary>The target of a <see cref="Crate"/>'s reference.</summary>
internal sealed class Depot : IIdentified<int>
{
    private Depot() { }

    public Depot(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public int Id { get; private set; }

    public string Name { get; set; } = "";
}

/// <summary>An entity versioned by <c>xmin</c>, which the database generates and the statements return (ADR-0016).</summary>
internal sealed class Tote
{
#pragma warning disable CS0649, IDE0044
    private uint _rowVersion;
#pragma warning restore CS0649, IDE0044

    private Tote() { }

    public Tote(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public int Id { get; private set; }

    public string Name { get; set; } = "";

    /// <summary>Gets or sets the generated version the instance carries.</summary>
    public uint RowVersion
    {
        get => _rowVersion;
        set => _rowVersion = value;
    }
}

/// <summary>A tenant-scoped entity with a counter version and a column: the update of every column binds them all.</summary>
internal sealed class Pallet
{
#pragma warning disable CS0649, IDE0044
    private int _version;
#pragma warning restore CS0649, IDE0044

    private Pallet() { }

    public Pallet(int id, string title)
    {
        Id = id;
        Title = title;
    }

    public int Id { get; private set; }

    public Guid Tenant { get; set; }

    public string Title { get; set; } = "";

    public int Version
    {
        get => _version;
        set => _version = value;
    }
}

/// <summary>An unversioned entity with no column but its key, which no update can set.</summary>
internal sealed class Marker
{
    private Marker() { }

    public Marker(int id) => Id = id;

    public int Id { get; private set; }
}

/// <summary>The owner of a collection that owns its key column (ADR-0019).</summary>
internal sealed class Dock
{
#pragma warning disable CS0649, IDE0044, CA1859
    private IList<Cargo> _cargo = new List<Cargo>();
#pragma warning restore CS0649, IDE0044, CA1859

    private Dock() { }

    public Dock(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public int Id { get; private set; }

    public string Name { get; set; } = "";

    public IList<Cargo> Cargo => _cargo;
}

/// <summary>The child of a key-owning collection: its owner's key is no member of it.</summary>
internal sealed class Cargo
{
    private Cargo() { }

    public Cargo(int id, string note)
    {
        Id = id;
        Note = note;
    }

    public int Id { get; private set; }

    public string Note { get; set; } = "";
}

/// <summary>An entity with two references to <see cref="Depot"/>, to prove fetched references are scoped per association.</summary>
internal sealed class Shipment : IIdentified<int>
{
#pragma warning disable CS0649, IDE0044
    private Reference<Depot, int> _origin;
    private Reference<Depot, int> _destination;
#pragma warning restore CS0649, IDE0044

    private Shipment() { }

    public Shipment(int id, string code)
    {
        Id = id;
        Code = code;
    }

    public int Id { get; private set; }

    public string Code { get; set; } = "";

    public Reference<Depot, int> Origin => _origin;

    public Reference<Depot, int> Destination => _destination;
}

/// <summary>A projected row read through <see cref="ISQLQuery.SetResultTransformer{TResult}"/>.</summary>
internal sealed record CrateSummary(int Id, string Title);

internal readonly struct CrateSummaryProjection : IProjection<CrateSummary>
{
    private const int Id = 0;
    private const int Title = 1;

    private static readonly ProjectionShape Members = ProjectionShape.Create(
        "Torpor.Tests.Sessions.Stateless.CrateSummary",
        ProjectionMember.Needed("Id", "Id", "id"),
        ProjectionMember.Needed("Title", "Title", "title")
    );

    public static ProjectionShape Shape => Members;

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) { }

    public static CrateSummary Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => new(reader.GetInt32(columns[Id]), reader.GetString(columns[Title]));
}

internal sealed class CrateMapping : ClassMapping<Crate>
{
    public CrateMapping()
    {
        Table("crates");
        Id<int>("<Id>k__BackingField");
        Property(crate => crate.Title);
        Version<int>("_version");
        ManyToOne<Depot?, int>("_depot");
        OneToMany<Slat>("_slats")
            .Inverse("_crate")
            .BatchSize(3)
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class SlatMapping : ClassMapping<Slat>
{
    public SlatMapping()
    {
        Table("slats");
        Id<int>("<Id>k__BackingField");
        Property(slat => slat.Label);
        ManyToOne<Crate, int>("_crate");
    }
}

internal sealed class DepotMapping : ClassMapping<Depot>
{
    public DepotMapping()
    {
        Table("depots");
        Id<int>("<Id>k__BackingField");
        Property(depot => depot.Name);
    }
}

internal sealed class ToteMapping : ClassMapping<Tote>
{
    public ToteMapping()
    {
        Table("totes");
        Id<int>("<Id>k__BackingField");
        Property(tote => tote.Name);
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}

internal sealed class MarkerMapping : ClassMapping<Marker>
{
    public MarkerMapping()
    {
        Table("markers");
        Id<int>("<Id>k__BackingField");
    }
}

internal sealed class DockMapping : ClassMapping<Dock>
{
    public DockMapping()
    {
        Table("docks");
        Id<int>("<Id>k__BackingField");
        Property(dock => dock.Name);
        OneToMany<Cargo>("_cargo").Key("dock_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class CargoMapping : ClassMapping<Cargo>
{
    public CargoMapping()
    {
        Table("cargo");
        Id<int>("<Id>k__BackingField");
        Property(cargo => cargo.Note);
    }
}

internal sealed class PalletMapping : ClassMapping<Pallet>
{
    public PalletMapping()
    {
        Table("pallets");
        Id<int>("<Id>k__BackingField");
        TenantId(pallet => pallet.Tenant);
        Property(pallet => pallet.Title);
        Version<int>("_version");
    }
}

internal readonly record struct StrictCode(string Value);

internal sealed class StrictCodeConverter : IValueConverter<StrictCode, string>
{
    public static string ToProvider(StrictCode value) => value.Value;

    public static StrictCode FromProvider(string value) =>
        value == "BAD" ? throw new FormatException("Rejected code 'BAD'.") : new(value);
}

/// <summary>An entity with a converted property, version, and reference to prove mid-row hydration/refresh failures keep state intact.</summary>
internal sealed class Tally
{
#pragma warning disable CS0649, IDE0044
    private int _version;
    private Reference<Depot, int> _depot;
#pragma warning restore CS0649, IDE0044

    private Tally() { }

    public Tally(int id, string title, StrictCode code)
    {
        Id = id;
        Title = title;
        Code = code;
    }

    public int Id { get; private set; }

    public string Title { get; set; } = "";

    public StrictCode Code { get; set; }

    public int Version
    {
        get => _version;
        set => _version = value;
    }

    public Reference<Depot, int> Depot => _depot;

    public void StoreIn(Depot depot) => _depot = depot;
}

internal sealed class ShipmentMapping : ClassMapping<Shipment>
{
    public ShipmentMapping()
    {
        Table("shipments");
        Id<int>("<Id>k__BackingField");
        Property(shipment => shipment.Code);
        ManyToOne<Depot?, int>("_origin");
        ManyToOne<Depot?, int>("_destination");
    }
}

internal sealed class TallyMapping : ClassMapping<Tally>
{
    public TallyMapping()
    {
        Table("tallies");
        Id<int>("<Id>k__BackingField");
        Property(tally => tally.Title);
        Property(tally => tally.Code).ConvertedBy<StrictCodeConverter, string>();
        Version<int>("_version");
        ManyToOne<Depot?, int>("_depot");
    }
}

/// <summary>An entity with a <see cref="byte"/> column, which cannot bind through unnest slices.</summary>
internal sealed class ByteTag
{
    private ByteTag() { }

    public ByteTag(int id, byte flags)
    {
        Id = id;
        Flags = flags;
    }

    public int Id { get; private set; }

    public byte Flags { get; set; }
}

/// <summary>An entity with an <see cref="sbyte"/> column, which cannot bind through unnest slices.</summary>
internal sealed class SByteTag
{
    private SByteTag() { }

    public SByteTag(int id, sbyte offset)
    {
        Id = id;
        Offset = offset;
    }

    public int Id { get; private set; }

    public sbyte Offset { get; set; }
}

internal sealed class ByteTagMapping : ClassMapping<ByteTag>
{
    public ByteTagMapping()
    {
        Table("byte_tags");
        Id<int>("<Id>k__BackingField");
        Property(tag => tag.Flags);
    }
}

internal sealed class SByteTagMapping : ClassMapping<SByteTag>
{
    public SByteTagMapping()
    {
        Table("sbyte_tags");
        Id<int>("<Id>k__BackingField");
        Property(tag => tag.Offset);
    }
}
