using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Reports TORP0166 for a many-to-many with a type of a table-per-hierarchy on either side (ADR-0035,
/// limits of Slice 1), and rejects the mapping that declares it, so no code is left out in silence.
/// </summary>
internal static class ManyToManyHierarchyRefusal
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
            { HierarchyRootIdentity: not null, Map: { } root } => root.ManyToMany.Select(
                collection =>
                    (
                        $"The many-to-many collection '{collection.FieldName}' of '{root.EntityDisplayName}'",
                        collection.Call
                    )
            ),
            { Map: { IsTph: false } flat } => flat
                .ManyToMany.Where(collection =>
                    hierarchyTypes.ContainsKey(collection.TargetIdentity)
                )
                .Select(collection =>
                    (
                        $"A many-to-many collection of '{hierarchyTypes[collection.TargetIdentity]}', a type of a hierarchy,",
                        collection.Call
                    )
                ),
            _ => [],
        };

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
