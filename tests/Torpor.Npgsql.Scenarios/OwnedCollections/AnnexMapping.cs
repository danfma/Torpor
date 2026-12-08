using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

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
