using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class TallyMapping : ClassMapping<Tally>
{
    public TallyMapping()
    {
        Table("tallies");
        Id<Guid>("_id");
        Field<string>("_title");
        Field<string>("_stamp");
        Version<int>("_version");

        OneToMany<TallyEntry>("_entries")
            .Key("tally_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);

        OneToMany<TallyAudit>("_audit")
            .Key("tally_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .OptimisticLock(false);
    }
}
