using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Every registration of one assembly in registry order, with the entities mapped more than once
/// (TORP0023), and the value conversions and component types of all its mappings, each once. The
/// duplicates are computed here, once, and the registry emitter and the diagnostic both read them.
/// </summary>
internal sealed record MappingRegistry(
    EquatableArray<RegistryEntry> Entries,
    EquatableArray<DuplicateMapping> Duplicates,
    EquatableArray<ValueConversionEntry> ValueConversions,
    EquatableArray<string> ComponentTypes,
    EquatableArray<string> RegistrationStatements
)
{
    /// <summary>Whether <c>AddTo</c> can be emitted: no entity is registered twice.</summary>
    public bool CanRegister => Duplicates.Count == 0;

    /// <summary>
    /// Orders the entries by persistence type and finds duplicate entities across all entries
    /// (every mapping of an entity, so <c>TORP0023</c> sees a hierarchy root mapped twice), and
    /// leaves out of the registry the entries with no generated persistence.
    /// </summary>
    public static MappingRegistry Of(IEnumerable<RegistryEntry> entries)
    {
        var ordered = entries.OrderBy(entry => entry.Persistence, StringComparer.Ordinal).ToList();
        var duplicates = DuplicateMapping.In(ordered);
        var emittable = ordered.Where(entry => entry.HasPersistence).ToList();

        var conversions = emittable.SelectMany(entry => entry.ValueConversions).Distinct();
        var components = emittable.SelectMany(entry => entry.ComponentTypes).Distinct();
        var statements = emittable.SelectMany(entry => entry.RegistrationStatements).Distinct();

        return new MappingRegistry(
            EquatableArray.From(emittable),
            duplicates,
            EquatableArray.From(conversions),
            EquatableArray.From(components),
            EquatableArray.From(statements)
        );
    }
}
