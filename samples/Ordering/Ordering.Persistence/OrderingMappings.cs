using Torpor.Sessions;

namespace Ordering.Persistence;

/// <summary>
/// The public entry point to the Ordering mappings. The generated <c>TorporMappings</c> registry
/// stays internal (ADR-0004, owner decision 3), so applications in other projects register through
/// this one-line wrapper.
/// </summary>
public static class OrderingMappings
{
    /// <summary>Registers every Ordering mapping.</summary>
    /// <param name="catalog">The catalog to register into, usually the one <c>SessionFactory.Create</c> passes.</param>
    public static void AddTo(MappingCatalog catalog) => TorporMappings.AddTo(catalog);
}
