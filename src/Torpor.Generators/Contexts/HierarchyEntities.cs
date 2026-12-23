using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// Gives each subtype of a table-per-hierarchy mapping what a context needs of it (ADR-0034,
/// Slice 7). A generator reads one mapping at a time, and a subtype has its columns only in the
/// layout of its root.
/// </summary>
internal static class HierarchyEntities
{
    /// <summary>
    /// The entities with every subtype completed. A subtype no row can be of is left out: it is
    /// registered nowhere, so a context cannot list it. One whose hierarchy was not laid out keeps
    /// no entity, as any rejected mapping does.
    /// </summary>
    public static EquatableArray<KnownEntity> Complete(ImmutableArray<KnownEntity> known)
    {
        var layouts = new Dictionary<string, KnownEntity>(StringComparer.Ordinal);

        foreach (var root in known.Where(entity => entity.Root is not null))
        {
            foreach (var subtype in root.Root!.Hierarchy!.Subtypes)
            {
                layouts[subtype.EntityIdentity] = root;
            }
        }

        return EquatableArray.From(known.SelectMany(entity => Completed(entity, layouts)));
    }

    private static IEnumerable<KnownEntity> Completed(
        KnownEntity known,
        Dictionary<string, KnownEntity> layouts
    )
    {
        if (
            known.Subclass is not { } subclass
            || !layouts.TryGetValue(known.Identity, out var root)
        )
        {
            return [known with { Root = null }];
        }

        var map = root.Root!;

        var subtype = map.Hierarchy!.Subtypes.First(candidate =>
            candidate.EntityIdentity == known.Identity
        );

        return subtype.HasRows
            ? [new KnownEntity(known.Identity, ContextEntity.Of(map, subtype, subclass))]
            : [];
    }
}
