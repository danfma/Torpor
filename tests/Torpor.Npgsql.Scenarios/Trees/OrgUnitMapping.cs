using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Trees;

namespace Torpor.Npgsql.Scenarios.Trees;

/// <summary>
/// <c>org_units</c>, whose <c>parent_id</c> references the same table: mapped as a plain
/// <c>Field&lt;Guid?&gt;</c> (ADR-0008, Decision 6, the workaround for TORP0031).
/// </summary>
public sealed class OrgUnitMapping : ClassMapping<OrgUnit>
{
    public OrgUnitMapping()
    {
        Table("org_units");
        Id<Guid>("_id");
        Field<Guid?>("_parentId");
        Field<string>("_name");
    }
}
