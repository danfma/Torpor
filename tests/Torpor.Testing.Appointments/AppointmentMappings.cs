using Torpor.Sessions;

namespace Torpor.Testing.Appointments;

/// <summary>The public entry point to the appointment mappings; the generated registry stays internal.</summary>
public static class AppointmentMappings
{
    /// <summary>Registers every appointment mapping and its enum conversions.</summary>
    /// <param name="catalog">The catalog to register into.</param>
    public static void AddTo(MappingCatalog catalog) => TorporMappings.AddTo(catalog);
}
