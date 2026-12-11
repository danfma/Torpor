using Torpor.Testing.Appointments;

namespace Torpor.Npgsql.Scenarios.Enums;

/// <summary>A DTO of enum members, projected from native SQL.</summary>
public sealed class AppointmentSummary
{
    public AppointmentStatus Status { get; set; }

    public AppointmentStatus? Previous { get; set; }

    public AppointmentKind Kind { get; set; }

    public Access Access { get; set; }

    public Mood Mood { get; set; }

    public Mood? Backup { get; set; }
}
