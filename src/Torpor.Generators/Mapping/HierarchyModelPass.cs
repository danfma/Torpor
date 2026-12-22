using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Gives the root of every complete hierarchy its <see cref="HierarchyModel"/>. It runs last, after
/// the references were resolved and the rejections propagated, so the model holds the members
/// generated code is written from.
/// </summary>
internal static class HierarchyModelPass
{
    public static EquatableArray<MappingResult> Apply(EquatableArray<MappingResult> resolved)
    {
        var subclasses = new Dictionary<string, SubclassMap>(StringComparer.Ordinal);
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        var results = resolved.ToArray();

        for (var index = 0; index < results.Length; index++)
        {
            if (
                results[index].HierarchyRootIdentity is not null
                && results[index].Subclass is { } subclass
            )
            {
                subclasses[subclass.EntityIdentity] = subclass;
                positions[subclass.EntityIdentity] = index;
            }
        }

        for (var index = 0; index < results.Length; index++)
        {
            if (
                results[index].Map is not { IsHierarchyComplete: true } root
                || ModelOf(root, subclasses) is not { } model
            )
            {
                continue;
            }

            if (HierarchySubtypeChecks.ReportAndValidate(root, model, results, positions))
            {
                results[index] = results[index] with { Map = root with { Hierarchy = model } };
            }
        }

        return EquatableArray.From(results);
    }

    /// <summary>The model of a root, or <see langword="null"/> when one of its subtypes is gone.</summary>
    private static HierarchyModel? ModelOf(
        EntityMap root,
        Dictionary<string, SubclassMap> subclasses
    )
    {
        var chains = new List<IReadOnlyList<SubclassMap>>(root.SubclassIdentities.Count);

        foreach (var identity in root.SubclassIdentities)
        {
            if (!subclasses.TryGetValue(identity, out var subclass))
            {
                return null;
            }

            chains.Add(ChainOf(subclass, root.EntityIdentity, subclasses));
        }

        return HierarchyModel.Of(root, chains);
    }

    /// <summary>A subtype's ancestors below the root, then itself.</summary>
    private static List<SubclassMap> ChainOf(
        SubclassMap subclass,
        string rootIdentity,
        Dictionary<string, SubclassMap> subclasses
    )
    {
        var chain = new List<SubclassMap> { subclass };

        for (
            var current = subclass;
            current.ParentEntityIdentity is { } parentIdentity
                && parentIdentity != rootIdentity
                && subclasses.TryGetValue(parentIdentity, out var parent);
            current = parent
        )
        {
            chain.Add(parent);
        }

        chain.Reverse();

        return chain;
    }
}
