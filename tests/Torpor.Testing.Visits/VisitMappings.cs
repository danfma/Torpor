using Torpor.Sessions;

namespace Torpor.Testing.Visits;

/// <summary>The public entry point to the visit mappings; the generated registry stays internal.</summary>
public static class VisitMappings
{
    /// <summary>Registers every visit mapping and its enum conversions.</summary>
    /// <param name="catalog">The catalog to register into.</param>
    public static void AddTo(MappingCatalog catalog) => TorporMappings.AddTo(catalog);
}
