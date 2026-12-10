using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class RosterMapping : ClassMapping<Roster>
{
    public RosterMapping()
    {
        Table("rosters");
        Id<Guid>("_id");
        Field<string>("_title");
        Field<string>("_stamp");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);

        OneToMany<RosterPerson>("_staff")
            .Key("roster_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}
