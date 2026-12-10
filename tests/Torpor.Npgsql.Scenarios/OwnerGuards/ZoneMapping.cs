using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class ZoneMapping : ClassMapping<Zone>
{
    public ZoneMapping()
    {
        Table("zones");
        Id<Guid>("_id");
        Field<string>("_name");
    }
}
