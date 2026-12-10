using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class TallyEntryMapping : ClassMapping<TallyEntry>
{
    public TallyEntryMapping()
    {
        Table("tally_entries");
        Id<Guid>("_id");
        Field<int>("_person");
    }
}
