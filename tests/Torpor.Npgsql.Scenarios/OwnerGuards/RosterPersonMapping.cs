using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class RosterPersonMapping : ClassMapping<RosterPerson>
{
    public RosterPersonMapping()
    {
        Table("roster_staff");
        Id<Guid>("_id");
        Field<int>("_person");
    }
}
