using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Every registration of one assembly in registry order, with the entities mapped more than once
/// (TORP0023). The duplicates are computed here, once, and the registry emitter and the diagnostic
/// both read them.
/// </summary>
internal sealed record MappingRegistry(
    EquatableArray<RegistryEntry> Entries,
    EquatableArray<DuplicateMapping> Duplicates
)
{
    /// <summary>Whether <c>AddTo</c> can be emitted: no entity is registered twice.</summary>
    public bool CanRegister => Duplicates.Count == 0;

    /// <summary>Orders the entries by persistence type and finds the duplicates among them.</summary>
    public static MappingRegistry Of(IEnumerable<RegistryEntry> entries)
    {
        var ordered = entries.OrderBy(entry => entry.Persistence, StringComparer.Ordinal).ToList();

        return new MappingRegistry(EquatableArray.From(ordered), DuplicateMapping.In(ordered));
    }
}
