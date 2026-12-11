namespace Torpor.Testing.Appointments;

/// <summary>A byte-backed enum, stored as a smallint by default.</summary>
public enum AppointmentKind : byte
{
    Visit = 1,
    Call = 2,
}
