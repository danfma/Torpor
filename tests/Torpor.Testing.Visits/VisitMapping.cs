using System;
using Torpor.Mapping;
using Torpor.Testing.Appointments;

namespace Torpor.Testing.Visits;

/// <summary>Stores the status as snake_case text, as the appointments do.</summary>
public sealed class VisitMapping : ClassMapping<Visit>
{
    public VisitMapping()
    {
        Table("visits");
        Id<Guid>("_id");
        Field<AppointmentStatus>("_status").AsString(EnumNaming.SnakeCase);
    }
}
