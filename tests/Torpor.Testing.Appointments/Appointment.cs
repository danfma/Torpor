using System;

namespace Torpor.Testing.Appointments;

/// <summary>An entity with one column of every enum storage (ADR-0021).</summary>
public sealed class Appointment
{
    private readonly Guid _id;
    private AppointmentStatus _status;
    private AppointmentStatus? _previous;
    private readonly AppointmentKind _kind;
    private readonly Access _access;
    private readonly Mood _mood;
    private Mood? _backup;

    public Appointment(
        Guid id,
        AppointmentStatus status,
        AppointmentKind kind,
        Access access,
        Mood mood
    )
    {
        _id = id;
        _status = status;
        _kind = kind;
        _access = access;
        _mood = mood;
    }

    private Appointment() { }

    public Guid Id => _id;

    public AppointmentStatus Status => _status;

    public AppointmentStatus? Previous => _previous;

    public AppointmentKind Kind => _kind;

    public Access Access => _access;

    public Mood Mood => _mood;

    public Mood? Backup => _backup;

    public void MoveTo(AppointmentStatus status)
    {
        _previous = _status;
        _status = status;
    }

    public void BackUpWith(Mood? mood) => _backup = mood;
}
