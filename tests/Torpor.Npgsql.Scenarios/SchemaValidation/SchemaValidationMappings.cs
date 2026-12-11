using System;
using Torpor.Mapping;
using Torpor.Npgsql.Scenarios.Documents;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Npgsql.Scenarios.SchemaValidation;

public sealed class InstrumentMapping : ClassMapping<Instrument>
{
    public InstrumentMapping()
    {
        Table("instruments");
        Id<Guid>("_id");
        TenantId<Guid>("_tenantId");
        Field<string>("_name");
        Field<string?>("_note");
        Field<decimal>("_price");
        Field<int>("_quantity");
        Field<long?>("_serial");
        Field<bool>("_active");
        Field<DateTimeOffset>("_listedAt");
        Field<DateOnly?>("_releasedOn");
        Field<byte[]?>("_photo");
        Version<int>("_version");
        Field<InstrumentStatus>("_status").AsString();
        Field<InstrumentLevel>("_level").AsInteger();
        Field<InstrumentTraits>("_traits").AsInteger();
        Field<InstrumentMood>("_mood").AsNativeEnum("sv_mood");
        Field<Torpor.Testing.Publishing.Documents.Canvas?>("_spec")
            .AsJsonb(DocumentsJsonContext.Default.Canvas);
        ManyToOne<Maker?, Guid>("_makerId").KeyOnly().Column("maker_id");
        Field<string[]>("_tags");
    }
}

public sealed class MakerMapping : ClassMapping<Maker>
{
    public MakerMapping()
    {
        Table("makers");
        Id<Guid>("_id");
        Field<string>("_name");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
        OneToMany<Part>("_parts").Key("maker_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class PartMapping : ClassMapping<Part>
{
    public PartMapping()
    {
        Table("parts");
        Id<Guid>("_id");
        Field<string>("_label");
    }
}

public sealed class CatalogueMapping : ClassMapping<Catalogue>
{
    public CatalogueMapping()
    {
        Schema("sv_registry");
        Table("catalogues");
        Id<Guid>("_id");
        Field<string>("_title");
    }
}

/// <summary>The schema validation mappings, with their enum columns, as the generated <c>AddTo</c> registers them.</summary>
public static class SchemaValidationMappings
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<InstrumentPersistence, Instrument, Guid, InstrumentSnapshot>();
        catalog.Add<MakerPersistence, Maker, Guid, MakerSnapshot>();
        catalog.Add<PartPersistence, Part, Guid, PartSnapshot>();
        catalog.Add<CataloguePersistence, Catalogue, Guid, CatalogueSnapshot>();

        // The enum columns of instruments, as the assembly's generated registry describes them.
        var everything = new MappingCatalog();

        TorporMappings.AddTo(everything);

        foreach (var column in everything.EnumColumns)
        {
            if (column.Table == TableName.From("instruments"))
            {
                catalog.AddEnumColumn(column);
            }
        }
    }
}
