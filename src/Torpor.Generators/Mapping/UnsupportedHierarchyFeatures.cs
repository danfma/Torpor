using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Reports TORP0166 for what a hierarchy cannot do until ADR-0034 Slice 5: associations in any of its
/// types, and other mappings that reference or collect one of them. It runs after the references
/// were resolved, so their own diagnostics are reported first, and rejects the mapping that declares
/// the feature, so no code is left out in silence.
/// </summary>
internal static class UnsupportedHierarchyFeatures
{
    /// <param name="hierarchies">The mappings before the resolution, which say what each hierarchy holds.</param>
    /// <param name="resolved">The same mappings after it.</param>
    public static ImmutableArray<MappingResult> Reject(
        EquatableArray<MappingResult> hierarchies,
        ImmutableArray<MappingResult> resolved
    )
    {
        var members = HierarchyTypesOf(hierarchies);

        if (members.Types.Count == 0)
        {
            return resolved;
        }

        return
        [
            .. resolved.Select(result =>
            {
                var features = FeaturesOf(result, members).ToList();

                return features.Count == 0 ? result : Rejected(result, features);
            }),
        ];
    }

    private static HierarchyTypes HierarchyTypesOf(EquatableArray<MappingResult> hierarchies)
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        var layouts = new Dictionary<string, HierarchyModel>(StringComparer.Ordinal);

        foreach (var result in hierarchies)
        {
            if (result.HierarchyRootIdentity is null)
            {
                continue;
            }

            if (result.Subclass is { } subclass)
            {
                types[result.EntityIdentity] = subclass.EntityDisplayName;
            }
            else if (result.Map is { } root)
            {
                types[result.EntityIdentity] = root.EntityDisplayName;

                if (root.Hierarchy is { } layout)
                {
                    layouts[result.EntityIdentity] = layout;
                }
            }
        }

        return new HierarchyTypes(types, layouts);
    }

    private static IEnumerable<(string Feature, SourceSpan? Call)> FeaturesOf(
        MappingResult result,
        HierarchyTypes hierarchies
    ) =>
        result switch
        {
            { HierarchyRootIdentity: not null, Map: { } root } => AssociationsOf(root),
            { HierarchyRootIdentity: { } rootIdentity, Subclass: { } subclass } => Associations(
                    subclass.EntityDisplayName,
                    subclass.Members,
                    subclass.Collections
                )
                .Concat(ColumnsNoTypeStores(rootIdentity, subclass, hierarchies)),
            { Map: { IsTph: false } flat } => AssociationsWith(flat, hierarchies.Types),
            _ => [],
        };

    private static IEnumerable<(string Feature, SourceSpan? Call)> AssociationsOf(EntityMap root) =>
        Associations(root.EntityDisplayName, root.Members, root.Collections)
            .Concat(
                root.ElementCollections.Select(bag =>
                    ($"The element collection '{bag.Name}' of '{root.EntityDisplayName}'", bag.Call)
                )
            );

    private static IEnumerable<(string Feature, SourceSpan? Call)> Associations(
        string entity,
        IEnumerable<MemberMap> members,
        IEnumerable<CollectionMap> collections
    ) =>
        members
            .Where(member => member.IsReference)
            .Select(member =>
                (
                    $"The many-to-one reference '{member.FieldName}' of '{entity}'",
                    member.Reference!.Call
                )
            )
            .Concat(
                collections.Select(collection =>
                    ($"The collection '{collection.FieldName}' of '{entity}'", collection.Call)
                )
            );

    /// <summary>The references and collections of a flat mapping whose other end is in a hierarchy.</summary>
    private static IEnumerable<(string Feature, SourceSpan? Call)> AssociationsWith(
        EntityMap flat,
        Dictionary<string, string> types
    ) =>
        flat
            .Members.Where(member =>
                member.IsReference && types.ContainsKey(member.Reference!.TargetIdentity)
            )
            .Select(member =>
                (
                    $"A many-to-one reference to '{types[member.Reference!.TargetIdentity]}', a type of a hierarchy,",
                    member.Reference.Call
                )
            )
            .Concat(
                flat.Collections.Where(collection => types.ContainsKey(collection.ChildIdentity))
                    .Select(collection =>
                        (
                            $"A collection of '{types[collection.ChildIdentity]}', a type of a hierarchy,",
                            collection.Call
                        )
                    )
            );

    /// <summary>
    /// Columns of an abstract type with no concrete type below, in a hierarchy where no concrete type
    /// has a column of its own: the runtime refuses such a shape at startup.
    /// </summary>
    private static IEnumerable<(string Feature, SourceSpan? Call)> ColumnsNoTypeStores(
        string rootIdentity,
        SubclassMap subclass,
        HierarchyTypes hierarchies
    )
    {
        if (
            subclass is { IsAbstract: true, Members.Count: > 0 }
            && hierarchies.Layouts.TryGetValue(rootIdentity, out var layout)
            && layout.ConcreteTypes.All(type => type.Members.Count == 0)
        )
        {
            yield return (
                $"The abstract '{subclass.EntityDisplayName}', which maps columns that no concrete type of its hierarchy stores,",
                null
            );
        }
    }

    private static MappingResult Rejected(
        MappingResult result,
        IEnumerable<(string Feature, SourceSpan? Call)> features
    ) =>
        result with
        {
            Map = null,
            Subclass = null,
            Diagnostics = EquatableArray.From(
                result.Diagnostics.Concat(
                    features.Select(feature =>
                        PipelineDiagnostic.OfSpan(
                            MappingDiagnostics.HierarchyFeatureNotSupported,
                            feature.Call ?? result.DeclarationSpan,
                            EquatableArray.From([feature.Feature])
                        )
                    )
                )
            ),
        };

    /// <summary>The display name of every type of a hierarchy by identity, and each root's layout.</summary>
    private sealed record HierarchyTypes(
        Dictionary<string, string> Types,
        Dictionary<string, HierarchyModel> Layouts
    );
}
