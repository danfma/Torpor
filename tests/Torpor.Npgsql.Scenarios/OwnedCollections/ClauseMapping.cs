using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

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
