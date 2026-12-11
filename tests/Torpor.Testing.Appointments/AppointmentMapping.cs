using System;
using Torpor.Mapping;

namespace Torpor.Testing.Appointments;

/// <summary>The appointments table: every enum storage, with the DDL constraints the registry exposes.</summary>
public sealed class AppointmentMapping : ClassMapping<Appointment>
{
    public AppointmentMapping()
    {
        Schema("enum_scenarios");
        Table("appointments");
        Id<Guid>("_id");
        Field<AppointmentStatus>("_status").AsString(EnumNaming.SnakeCase);
        Field<AppointmentStatus?>("_previous").AsString(EnumNaming.SnakeCase);
        Field<AppointmentKind>("_kind");
        Field<Access>("_access");
        Field<Mood>("_mood").AsNativeEnum("enum_scenarios.mood");
        Field<Mood?>("_backup").AsNativeEnum("enum_scenarios.mood");
    }
}
