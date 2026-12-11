using System;
using Torpor.Testing.Appointments;

namespace Torpor.Testing.Visits;

/// <summary>An entity whose status is the enum of another assembly, stored the same way.</summary>
public sealed class Visit
{
    private readonly Guid _id;
    private AppointmentStatus _status;

    public Visit(Guid id, AppointmentStatus status)
    {
        _id = id;
        _status = status;
    }

    private Visit() { }

    public Guid Id => _id;

    public AppointmentStatus Status => _status;
}
