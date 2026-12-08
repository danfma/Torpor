using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

public sealed class DossierMapping : ClassMapping<Dossier>
{
    public DossierMapping()
    {
        Schema("custody");
        Table("dossiers");
        Id<Guid>("_id");
        Field<Guid>("_tenantId").Column("tenant_id");
        Field<string>("_title");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
        OneToMany<Annex>("_annexes")
            .Key("dossier_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(5);
        OneToMany<Clause>("_clauses")
            .Key("dossier_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class AnnexMapping : ClassMapping<Annex>
{
    public AnnexMapping()
    {
        Schema("custody");
        Table("annexes");
        Id<Guid>("_id");
        Field<Guid>("_tenantId").Column("tenant_id");
        Field<string>("_note");
    }
}

public sealed class ClauseMapping : ClassMapping<Clause>
{
    public ClauseMapping()
    {
        Schema("custody");
        Table("clauses");
        Id<Guid>("_id");
        Field<Guid>("_tenantId").Column("tenant_id");
        Field<string>("_text");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
