using System;

namespace Torpor.Testing.Appointments;

/// <summary>
/// The same enums in a table the scenarios apply no constraint to, so a scenario can store a value the enum
/// does not declare and watch the read refuse it.
/// </summary>
public sealed class LegacyAppointment
{
    private Guid _id;
    private AppointmentStatus _status;
    private AppointmentKind _kind;
    private Access _access;
    private Mood _mood;

    private LegacyAppointment() { }

    public Guid Id => _id;

    public AppointmentStatus Status => _status;

    public AppointmentKind Kind => _kind;

    public Access Access => _access;

    public Mood Mood => _mood;
}
