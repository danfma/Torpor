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
    EquatableArray<string> EnumStatements,
    EquatableArray<string> DocumentStatements
)
{
    /// <summary>Whether <c>AddTo</c> can be emitted: no entity is registered twice.</summary>
    public bool CanRegister => Duplicates.Count == 0;

    /// <summary>Orders the entries by persistence type and finds the duplicates among them.</summary>
    public static MappingRegistry Of(IEnumerable<RegistryEntry> entries)
    {
        var ordered = entries.OrderBy(entry => entry.Persistence, StringComparer.Ordinal).ToList();

        var conversions = ordered.SelectMany(entry => entry.ValueConversions).Distinct();
        var components = ordered.SelectMany(entry => entry.ComponentTypes).Distinct();
        var enumStatements = ordered.SelectMany(entry => entry.EnumStatements).Distinct();
        var documentStatements = ordered.SelectMany(entry => entry.DocumentStatements).Distinct();

        return new MappingRegistry(
            EquatableArray.From(ordered),
            DuplicateMapping.In(ordered),
            EquatableArray.From(conversions),
            EquatableArray.From(components),
            EquatableArray.From(enumStatements),
            EquatableArray.From(documentStatements)
        );
    }
}
