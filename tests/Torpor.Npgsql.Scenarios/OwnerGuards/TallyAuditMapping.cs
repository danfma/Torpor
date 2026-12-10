using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class TallyAuditMapping : ClassMapping<TallyAudit>
{
    public TallyAuditMapping()
    {
        Table("tally_audit");
        Id<Guid>("_id");
        Field<string>("_note");
    }
}
