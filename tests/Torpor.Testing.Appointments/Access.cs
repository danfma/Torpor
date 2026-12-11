using System;

namespace Torpor.Testing.Appointments;

/// <summary>A flags enum, stored as an integer.</summary>
[Flags]
public enum Access
{
    None = 0,
    Read = 1,
    Write = 2,
    Admin = 4,
}
