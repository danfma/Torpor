using System;
using Torpor.Mapping;

namespace Torpor.Testing.Appointments;

/// <summary>The legacy table: the same storages; the scenarios apply no constraint to it, so it can hold what the enums do not declare.</summary>
public sealed class LegacyAppointmentMapping : ClassMapping<LegacyAppointment>
{
    public LegacyAppointmentMapping()
    {
        Schema("enum_scenarios");
        Table("legacy_appointments");
        Id<Guid>("_id");
        Field<AppointmentStatus>("_status").AsString(EnumNaming.SnakeCase);
        Field<AppointmentKind>("_kind");
        Field<Access>("_access");
        Field<Mood>("_mood").AsNativeEnum("enum_scenarios.mood");
    }
}
