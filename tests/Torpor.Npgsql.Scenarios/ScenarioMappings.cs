using Ordering.Persistence;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios;

/// <summary>The mappings the scenarios use: the Ordering sample's registry plus the parcel mapping of this assembly.</summary>
public static class ScenarioMappings
{
    /// <summary>Registers every mapping of the scenarios.</summary>
    /// <param name="catalog">The catalog to register into.</param>
    public static void AddTo(MappingCatalog catalog)
    {
        OrderingMappings.AddTo(catalog);
        TorporMappings.AddTo(catalog);
    }
}
