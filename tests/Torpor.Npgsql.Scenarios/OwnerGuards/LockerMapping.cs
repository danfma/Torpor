using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

public sealed class LockerMapping : ClassMapping<Locker>
{
    public LockerMapping()
    {
        Table("lockers");
        Id<Guid>("_id");
        Field<string>("_label");
        Field<Guid?>("_zoneId").Column("zone_id");
    }
}
