using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Torpor.Generators.Mapping;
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
    /// The entities with every subtype completed. A subtype no row can be of has no entity: it is
    /// registered nowhere, so a context cannot list it. One whose hierarchy was not laid out keeps
    /// no entity, as any rejected mapping does.
    /// </summary>
    public static EquatableArray<KnownEntity> Complete(ImmutableArray<ReadEntity> read)
    {
        var layouts = new Dictionary<string, (EntityMap Root, HierarchySubtype Subtype)>(
            StringComparer.Ordinal
        );

        foreach (var entity in read)
        {
            if (entity.Root is { Hierarchy: { } hierarchy } root)
            {
                foreach (var subtype in hierarchy.Subtypes)
                {
                    layouts[subtype.EntityIdentity] = (root, subtype);
                }
            }
        }

        var owners = new Dictionary<string, CollectionOwner>(StringComparer.Ordinal);

        foreach (var entity in read)
        {
            if (entity.Owner is { } owner)
            {
                owners[entity.Identity] = owner;
            }
        }

        return EquatableArray.From(read.SelectMany(entity => Completed(entity, layouts, owners)));
    }

    private static IEnumerable<KnownEntity> Completed(
        ReadEntity read,
        Dictionary<string, (EntityMap Root, HierarchySubtype Subtype)> layouts,
        Dictionary<string, CollectionOwner> owners
    )
    {
        if (
            read.Subclass is not { } subclass
            || !layouts.TryGetValue(read.Identity, out var layout)
        )
        {
            return [new KnownEntity(read.Identity, read.Entity, read.Owner)];
        }

        return
        [
            layout.Subtype.HasRows
                ? new KnownEntity(
                    read.Identity,
                    ContextEntity.Of(layout.Root, layout.Subtype, subclass) with
                    {
                        CollectionNames = CollectionsOf(layout.Root, layout.Subtype, owners),
                    },
                    read.Owner
                )
                : KnownEntity.WithoutRows(read.Identity),
        ];
    }

    /// <summary>The collections a subtype has: those of its own class and of every class above it.</summary>
    private static EquatableArray<string> CollectionsOf(
        EntityMap root,
        HierarchySubtype subtype,
        Dictionary<string, CollectionOwner> owners
    ) =>
        EquatableArray.From(
            subtype
                .ChainIdentities.Where(owners.ContainsKey)
                .SelectMany(identity => owners[identity].Collections)
                .Select(collection => collection.Name)
                .Concat(
                    root.Hierarchy!.ElementCollections.Where(element =>
                            subtype.ChainIdentities.Contains(element.DeclaringIdentity)
                        )
                        .Select(element => element.Declaration.Name)
                )
        );
}
