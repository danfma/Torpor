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
        var hierarchyTypes = HierarchyTypesOf(hierarchies);

        if (hierarchyTypes.Count == 0)
        {
            return resolved;
        }

        return
        [
            .. resolved.Select(result =>
            {
                var features = FeaturesOf(result, hierarchyTypes).ToList();

                return features.Count == 0 ? result : Rejected(result, features);
            }),
        ];
    }

    /// <summary>The display name of every type of a hierarchy, by identity.</summary>
    private static Dictionary<string, string> HierarchyTypesOf(
        EquatableArray<MappingResult> hierarchies
    )
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal);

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
            }
        }

        return types;
    }

    private static IEnumerable<(string Feature, SourceSpan? Call)> FeaturesOf(
        MappingResult result,
        Dictionary<string, string> hierarchyTypes
    ) =>
        result switch
        {
            { HierarchyRootIdentity: not null, Map: { } root } => AssociationsOf(root),
            { HierarchyRootIdentity: not null, Subclass: { } subclass } => Associations(
                subclass.EntityDisplayName,
                subclass.Members,
                subclass.Collections
            ),
            { Map: { IsTph: false } flat } => AssociationsWith(flat, hierarchyTypes),
            _ => [],
        };

    private static IEnumerable<(string Feature, SourceSpan? Call)> AssociationsOf(EntityMap root) =>
        Associations(root.EntityDisplayName, root.Members, root.Collections)
            .Concat(
                root.ElementCollections.Select(bag =>
                    ($"The element collection '{bag.Name}' of '{root.EntityDisplayName}'", bag.Call)
                )
            )
            .Concat(
                root.ManyToMany.Select(collection =>
                    (
                        $"The many-to-many collection '{collection.FieldName}' of '{root.EntityDisplayName}'",
                        collection.Call
                    )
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
            )
            .Concat(
                flat.ManyToMany.Where(collection => types.ContainsKey(collection.TargetIdentity))
                    .Select(collection =>
                        (
                            $"A many-to-many collection of '{types[collection.TargetIdentity]}', a type of a hierarchy,",
                            collection.Call
                        )
                    )
            );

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
}
