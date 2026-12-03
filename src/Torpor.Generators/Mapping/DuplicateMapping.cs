using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// A mapping whose entity another mapping of the same assembly maps too (TORP0023): a catalog holds
/// one mapping per entity, so the registry cannot register both. Entities are compared by CLR
/// identity, the way the catalog tells them apart at run time.
/// </summary>
/// <param name="Mapping">The name of the mapping to report on, as messages name it.</param>
/// <param name="MappingMetadataName">The CLR name of that mapping, to find its class.</param>
/// <param name="Entity">The entity, as messages name it.</param>
/// <param name="Mappings">Every mapping of that entity, comma-separated.</param>
internal sealed record DuplicateMapping(
    string Mapping,
    string MappingMetadataName,
    string Entity,
    string Mappings
)
{
    private const string GlobalPrefix = "global::";

    /// <summary>One entry per mapping of an entity mapped more than once, in registry order.</summary>
    public static EquatableArray<DuplicateMapping> In(IEnumerable<RegistryEntry> entries)
    {
        var duplicates = entries
            .GroupBy(entry => entry.EntityIdentity)
            .Where(group => group.Count() > 1)
            .SelectMany(group =>
            {
                var mappings = string.Join(", ", group.Select(entry => entry.Mapping));
                var entity = group.First().Entity.Replace(GlobalPrefix, "");

                return group.Select(entry => new DuplicateMapping(
                    entry.Mapping,
                    entry.MappingMetadataName,
                    entity,
                    mappings
                ));
            });

        return EquatableArray.From(duplicates);
    }
}
