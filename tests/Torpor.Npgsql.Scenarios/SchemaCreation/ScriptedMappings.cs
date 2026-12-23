using System;
using System.Linq;
using Torpor.Mapping;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

public sealed class SpecimenMapping : ClassMapping<Specimen>
{
    public SpecimenMapping()
    {
        Table("specimens");
        Id<Guid>("_id");
        Field<bool>("_flag");
        Field<byte>("_byte");
        Field<sbyte>("_signed");
        Field<short>("_short");
        Field<int>("_int");
        Field<long>("_long");
        Field<float>("_float");
        Field<double>("_double");
        Field<decimal>("_decimal");
        Field<string>("_text");
        Field<char>("_letter");
        Field<Guid>("_key");
        Field<DateTime>("_moment");
        Field<DateTimeOffset>("_instant");
        Field<DateOnly>("_day");
        Field<TimeOnly>("_time");
        Field<TimeSpan>("_span");
        Field<byte[]>("_bytes");
        Field<int[]>("_numbers");
        Field<string[]>("_words");
        Field<int?>("_missing");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}

public sealed class RegionalWarehouseMapping : ClassMapping<RegionalWarehouse>
{
    public RegionalWarehouseMapping()
    {
        Schema("logistics");
        Table("regional_distribution_warehouses");
        Id<Guid>("_id");
        TenantId<Guid>("_tenantId");
        OneToMany<StorageBin>("_bins").Inverse("_warehouse");

        Bag<string>("_labels")
            .Table("warehouse_labels")
            .Key("warehouse_id")
            .Element(e => e.Column("label"));
    }
}

public sealed class StorageBinMapping : ClassMapping<StorageBin>
{
    public StorageBinMapping()
    {
        Table("regional_distribution_storage_bins");
        Id<Guid>("_id");
        TenantId<Guid>("_tenantId");
        ManyToOne<RegionalWarehouse, Guid>("_warehouse").Column("regional_warehouse_id");
    }
}

public sealed class FolderMapping : ClassMapping<Folder>
{
    public FolderMapping()
    {
        Table("folders");
        Id<Guid>("_id");
    }
}

public sealed class NamedFolderMapping : ClassMapping<NamedFolder>
{
    public NamedFolderMapping()
    {
        Table("folders");
        Id<Guid>("_id");
        Field<string>("_name");
    }
}

public sealed class ShortcutMapping : ClassMapping<Shortcut>
{
    public ShortcutMapping()
    {
        Table("shortcuts");
        Id<Guid>("_id");
        ManyToOne<NamedFolder, Guid>("_target").Column("folder_id");
    }
}

public sealed class DialMapping : ClassMapping<Dial>
{
    public DialMapping()
    {
        Table("dials");
        Id<Guid>("<Id>k__BackingField");
        Property(dial => dial.Shape).AsNativeEnum("public.circle");
    }
}

public sealed class AlmanacMapping : ClassMapping<Almanac>
{
    public AlmanacMapping()
    {
        Schema("public");
        Table("almanacs");
        Id<Guid>("_id");
    }
}

/// <summary>The mappings of the creation script scenarios.</summary>
public static class ScriptedMappings
{
    public static void Types(MappingCatalog catalog) =>
        catalog.Add<SpecimenPersistence, Specimen, Guid, SpecimenSnapshot>();

    public static void CatalogNamedEnum(MappingCatalog catalog)
    {
        var registry = new MappingCatalog();

        TorporMappings.AddTo(registry);
        catalog.Add<DialPersistence, Dial, Guid, DialSnapshot>();

        foreach (var column in registry.EnumColumns.Where(column => column.Table.Name == "dials"))
        {
            catalog.AddEnumColumn(column);
        }
    }

    public static void Tenants(MappingCatalog catalog)
    {
        catalog.Add<
            RegionalWarehousePersistence,
            RegionalWarehouse,
            Guid,
            RegionalWarehouseSnapshot
        >();

        catalog.Add<StorageBinPersistence, StorageBin, Guid, StorageBinSnapshot>();
    }

    public static void PublicSchema(MappingCatalog catalog) =>
        catalog.Add<AlmanacPersistence, Almanac, Guid, AlmanacSnapshot>();

    public static void SharedTable(MappingCatalog catalog)
    {
        catalog.Add<FolderPersistence, Folder, Guid, FolderSnapshot>();
        catalog.Add<NamedFolderPersistence, NamedFolder, Guid, NamedFolderSnapshot>();
        catalog.Add<ShortcutPersistence, Shortcut, Guid, ShortcutSnapshot>();
    }
}
