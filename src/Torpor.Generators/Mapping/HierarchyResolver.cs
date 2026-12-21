using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Resolves <c>SubclassMapping&lt;TSub&gt;</c> hierarchies against <c>ClassMapping&lt;TRoot&gt;</c>
/// mappings in the same compilation (ADR-0034). Purely value-equal with zero Roslyn symbol or
/// compilation dependencies; the cross-assembly fallback (<c>TORP0153</c> vs <c>TORP0150</c>) runs
/// only for orphaned subclasses emitted with non-empty <see cref="MappingResult.OrphanAncestors"/>.
/// </summary>
internal static class HierarchyResolver
{
    private const int MaxConcreteTypes = 255;

    /// <summary>Resolves all hierarchy relationships and hierarchy-level diagnostics.</summary>
    public static EquatableArray<MappingResult> ResolveAll(ImmutableArray<MappingResult> read)
    {
        var results = read.ToArray();
        var added = results.Select(_ => new List<PipelineDiagnostic>()).ToArray();
        var rejected = new bool[results.Length];
        var orphans = new EquatableArray<string>[results.Length];

        var classesByEntity = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var subclassesByEntity = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var rejectedRoots = new HashSet<string>(StringComparer.Ordinal);
        var rejectedSubclasses = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < results.Length; i++)
        {
            var item = results[i];

            if (item.IsSubclass)
            {
                AddIndex(subclassesByEntity, item.EntityIdentity, i);

                if (item.Subclass is null)
                {
                    rejected[i] = true;
                    rejectedSubclasses.Add(item.EntityIdentity);
                }
            }
            else
            {
                AddIndex(classesByEntity, item.EntityIdentity, i);

                if (item.Map is null)
                {
                    rejected[i] = true;
                    rejectedRoots.Add(item.EntityIdentity);
                }
            }
        }

        // TORP0156: entity has both ClassMapping and SubclassMapping, or multiple SubclassMappings.
        foreach (var pair in subclassesByEntity)
        {
            var entityId = pair.Key;
            var subIndices = pair.Value;
            var hasClass = classesByEntity.TryGetValue(entityId, out var classIndices);

            if (subIndices.Count <= 1 && !hasClass)
            {
                continue;
            }

            var involved = hasClass ? classIndices!.Concat(subIndices).ToList() : subIndices;

            var names = string.Join(
                ", ",
                involved
                    .Select(idx =>
                        results[idx].MappingMetadataName ?? results[idx].MappingName ?? ""
                    )
                    .OrderBy(name => name, StringComparer.Ordinal)
            );

            var display = results[involved[0]].EntityDisplayName ?? entityId;

            foreach (var idx in involved)
            {
                AddDiagnostic(
                    added[idx],
                    MappingDiagnostics.DuplicateHierarchyMapping,
                    results[idx].DeclarationSpan,
                    display,
                    names
                );

                rejected[idx] = true;

                if (results[idx].IsSubclass)
                {
                    rejectedSubclasses.Add(results[idx].EntityIdentity);
                }
                else
                {
                    rejectedRoots.Add(results[idx].EntityIdentity);
                }
            }
        }

        var attachedByRoot = new Dictionary<int, List<int>>();
        var parentBySub = new Dictionary<int, string>();
        var rootBySub = new Dictionary<int, int>();
        var rootHasRejectedSubclass = new HashSet<string>(StringComparer.Ordinal);

        // Attach every valid subclass to its nearest mapped ancestor and root.
        for (var i = 0; i < results.Length; i++)
        {
            var item = results[i];

            if (!item.IsSubclass || rejected[i] || item.Subclass is not { } sub)
            {
                continue;
            }

            var matchedRootIndex = -1;
            var matchedRejectedRoot = false;
            var matchedRejectedSub = false;
            string? nearestParent = null;

            foreach (var ancestor in sub.AncestorIdentities)
            {
                if (nearestParent is null)
                {
                    if (subclassesByEntity.TryGetValue(ancestor, out var ancestorSubs))
                    {
                        if (ancestorSubs.Any(idx => rejected[idx]))
                        {
                            matchedRejectedSub = true;
                        }
                        else
                        {
                            nearestParent = ancestor;
                        }
                    }
                }

                if (classesByEntity.TryGetValue(ancestor, out var rootIndices))
                {
                    if (rootIndices.Any(idx => rejectedRoots.Contains(results[idx].EntityIdentity)))
                    {
                        matchedRejectedRoot = true;
                        rootHasRejectedSubclass.Add(ancestor);
                    }
                    else
                    {
                        matchedRootIndex = rootIndices[0];
                        nearestParent ??= results[matchedRootIndex].EntityIdentity;
                    }

                    break;
                }
            }

            if (matchedRejectedRoot)
            {
                // Suppress cascading TORP0150/TORP0151 when the root mapping already failed.
                rejected[i] = true;
                rejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            if (matchedRootIndex < 0)
            {
                if (matchedRejectedSub)
                {
                    rejected[i] = true;
                    rejectedSubclasses.Add(sub.EntityIdentity);

                    continue;
                }

                orphans[i] = sub.AncestorIdentities;
                rejected[i] = true;
                rejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            if (matchedRejectedSub)
            {
                rootHasRejectedSubclass.Add(results[matchedRootIndex].EntityIdentity);
                rejected[i] = true;
                rejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            var rootMap = results[matchedRootIndex].Map!;

            if (rootMap.Discriminator is null)
            {
                AddDiagnostic(
                    added[i],
                    MappingDiagnostics.SubclassRootHasNoDiscriminator,
                    item.DeclarationSpan,
                    sub.EntityDisplayName,
                    rootMap.EntityDisplayName
                );

                rejected[i] = true;
                rejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            rootBySub[i] = matchedRootIndex;
            parentBySub[i] = nearestParent!;

            if (!attachedByRoot.TryGetValue(matchedRootIndex, out var list))
            {
                attachedByRoot[matchedRootIndex] = list = [];
            }

            list.Add(i);
        }

        // Also note rejected subclasses whose ancestor is a valid root so we don't emit false TORP0162.
        for (var i = 0; i < results.Length; i++)
        {
            var item = results[i];

            if (!item.IsSubclass || !rejected[i] || item.AncestorIdentities.Count == 0)
            {
                continue;
            }

            foreach (var ancestor in item.AncestorIdentities)
            {
                if (classesByEntity.ContainsKey(ancestor))
                {
                    rootHasRejectedSubclass.Add(ancestor);

                    break;
                }
            }
        }

        // Validate every TPH root hierarchy.
        for (var i = 0; i < results.Length; i++)
        {
            var item = results[i];

            if (item.IsSubclass || rejected[i] || item.Map is not { IsTph: true } rootMap)
            {
                continue;
            }

            var subIndices = attachedByRoot.TryGetValue(i, out var found)
                ? found
                    .OrderBy(
                        idx => results[idx].Subclass!.MappingMetadataName,
                        StringComparer.Ordinal
                    )
                    .ToList()
                : [];

            var disc = rootMap.Discriminator!;
            var concreteCount =
                (!item.IsAbstract ? 1 : 0) + subIndices.Count(idx => !results[idx].IsAbstract);

            if (concreteCount == 0)
            {
                if (!rootHasRejectedSubclass.Contains(rootMap.EntityIdentity))
                {
                    AddDiagnostic(
                        added[i],
                        MappingDiagnostics.HierarchyHasNoConcreteType,
                        item.DeclarationSpan,
                        rootMap.EntityDisplayName
                    );
                }

                RejectHierarchy(i, subIndices, rejected);

                continue;
            }

            if (concreteCount > MaxConcreteTypes)
            {
                AddDiagnostic(
                    added[i],
                    MappingDiagnostics.TooManyConcreteSubtypes,
                    item.DeclarationSpan,
                    rootMap.EntityDisplayName,
                    concreteCount.ToString(CultureInfo.InvariantCulture)
                );

                RejectHierarchy(i, subIndices, rejected);

                continue;
            }

            var hierarchyInvalid = false;

            // TORP0154 (concrete subclass omits DiscriminatorValue) & TORP0160 (type mismatch).
            foreach (var subIdx in subIndices)
            {
                var sub = results[subIdx].Subclass!;

                if (sub.IsAbstract)
                {
                    continue;
                }

                if (sub.DiscriminatorValue is not { } value)
                {
                    AddDiagnostic(
                        added[subIdx],
                        MappingDiagnostics.MissingDiscriminatorValue,
                        results[subIdx].DeclarationSpan,
                        sub.EntityDisplayName
                    );

                    rejected[subIdx] = true;
                    hierarchyInvalid = true;

                    continue;
                }

                if (value.ValueTypeIdentity != disc.TypeIdentity)
                {
                    AddDiagnostic(
                        added[subIdx],
                        MappingDiagnostics.InvalidDiscriminatorValue,
                        value.Call ?? results[subIdx].DeclarationSpan,
                        sub.EntityDisplayName,
                        disc.TypeDisplay
                    );

                    rejected[subIdx] = true;
                    hierarchyInvalid = true;
                }
            }

            // TORP0161: duplicate DiscriminatorValue across concrete types in the hierarchy.
            var discValues =
                new List<(int ResultIndex, string EntityDisplay, DiscriminatorValueSpec Value)>();

            if (!item.IsAbstract && rootMap.DiscriminatorValue is { } rootValue)
            {
                discValues.Add((i, rootMap.EntityDisplayName, rootValue));
            }

            foreach (var subIdx in subIndices)
            {
                if (
                    !rejected[subIdx]
                    && results[subIdx].Subclass
                        is { IsAbstract: false, DiscriminatorValue: { } subValue } sub
                )
                {
                    discValues.Add((subIdx, sub.EntityDisplayName, subValue));
                }
            }

            foreach (
                var group in discValues
                    .GroupBy(entry => entry.Value.ConstantKey, StringComparer.Ordinal)
                    .Where(group => group.Count() > 1)
            )
            {
                var entities = string.Join(
                    ", ",
                    group
                        .Select(entry => entry.EntityDisplay)
                        .OrderBy(name => name, StringComparer.Ordinal)
                );

                foreach (var entry in group)
                {
                    AddDiagnostic(
                        added[entry.ResultIndex],
                        MappingDiagnostics.DuplicateDiscriminatorValue,
                        entry.Value.Call ?? results[entry.ResultIndex].DeclarationSpan,
                        entry.Value.Display,
                        rootMap.EntityDisplayName,
                        entities
                    );

                    rejected[entry.ResultIndex] = true;
                }

                hierarchyInvalid = true;
            }

            // TORP0158: duplicate column names across discriminator, root, and subclasses (case-insensitive).
            var columnClaims =
                new List<(int ResultIndex, string ColumnName, string OwnerDisplay)>();

            columnClaims.Add(
                (i, disc.ColumnName, $"discriminator on '{rootMap.EntityDisplayName}'")
            );

            foreach (var column in rootMap.Columns)
            {
                columnClaims.Add((i, column.ColumnName, rootMap.EntityDisplayName));
            }

            foreach (var subIdx in subIndices)
            {
                var sub = results[subIdx].Subclass!;

                foreach (var column in sub.Members.SelectMany(member => member.Columns))
                {
                    columnClaims.Add((subIdx, column.ColumnName, sub.EntityDisplayName));
                }
            }

            foreach (
                var group in columnClaims
                    .GroupBy(claim => claim.ColumnName, StringComparer.OrdinalIgnoreCase)
                    .Where(group => group.Select(claim => claim.ResultIndex).Distinct().Count() > 1)
            )
            {
                var owners = string.Join(
                    ", ",
                    group
                        .Select(claim => claim.OwnerDisplay)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(name => name, StringComparer.Ordinal)
                );

                foreach (
                    var subIdx in group
                        .Select(claim => claim.ResultIndex)
                        .Distinct()
                        .Where(idx => idx != i)
                )
                {
                    AddDiagnostic(
                        added[subIdx],
                        MappingDiagnostics.DuplicateHierarchyColumn,
                        results[subIdx].DeclarationSpan,
                        group.First().ColumnName,
                        rootMap.EntityDisplayName,
                        owners
                    );

                    rejected[subIdx] = true;
                }

                hierarchyInvalid = true;
            }

            // Per-inheritance-chain TORP0008 (siblings may reuse private member names like _code).
            var subByEntity = subIndices.ToDictionary(
                idx => results[idx].EntityIdentity,
                idx => results[idx].Subclass!,
                StringComparer.Ordinal
            );

            var indexByEntity = subIndices.ToDictionary(
                idx => results[idx].EntityIdentity,
                idx => idx,
                StringComparer.Ordinal
            );

            foreach (var subIdx in subIndices)
            {
                if (rejected[subIdx])
                {
                    continue;
                }

                var sub = results[subIdx].Subclass!;
                var chain = BuildChain(sub, parentBySub, subIndices, results, subByEntity);
                var taggedNames = new List<(int OwnerIndex, string Name)>();

                foreach (
                    var name in rootMap
                        .Members.SelectMany(member => member.AccessorNames)
                        .Concat(
                            rootMap.Collections.SelectMany(collection => collection.AccessorNames)
                        )
                )
                {
                    taggedNames.Add((i, name));
                }

                foreach (var node in chain)
                {
                    var nodeIdx = indexByEntity[node.EntityIdentity];

                    foreach (
                        var name in node
                            .Members.SelectMany(member => member.AccessorNames)
                            .Concat(
                                node.Collections.SelectMany(collection => collection.AccessorNames)
                            )
                    )
                    {
                        taggedNames.Add((nodeIdx, name));
                    }
                }

                foreach (
                    var group in taggedNames
                        .GroupBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                        .Where(group =>
                            group.Any(entry => entry.OwnerIndex == subIdx)
                            && group.Any(entry => entry.OwnerIndex != subIdx)
                        )
                )
                {
                    AddDiagnostic(
                        added[subIdx],
                        MappingDiagnostics.DuplicateMember,
                        results[subIdx].DeclarationSpan,
                        string.Join(", ", group.Select(entry => $"'{entry.Name}'"))
                    );

                    rejected[subIdx] = true;
                    hierarchyInvalid = true;
                }
            }

            if (hierarchyInvalid)
            {
                RejectHierarchy(i, subIndices, rejected);

                continue;
            }

            // Finalize root and subclass maps with resolved hierarchy metadata.
            var allColumns = EquatableArray.From(
                columnClaims.Select(claim => claim.ColumnName).Distinct(StringComparer.Ordinal)
            );

            var allUnlent = EquatableArray.From(
                rootMap
                    .Members.Where(member => member.RefusesToLend)
                    .Concat(
                        subIndices.SelectMany(idx =>
                            results[idx].Subclass!.Members.Where(member => member.RefusesToLend)
                        )
                    )
                    .SelectMany(member => member.Columns)
                    .Select(column => column.ColumnName)
                    .Distinct(StringComparer.Ordinal)
            );

            var rootTarget = rootMap.AsTarget;

            results[i] = item with
            {
                Map = rootMap with
                {
                    SubclassIdentities = EquatableArray.From(
                        subIndices.Select(idx => results[idx].EntityIdentity)
                    ),
                },
            };

            foreach (var subIdx in subIndices)
            {
                var sub = results[subIdx].Subclass!;

                results[subIdx] = results[subIdx] with
                {
                    Subclass = sub with
                    {
                        RootEntityIdentity = rootMap.EntityIdentity,
                        RootEntityDisplayName = rootMap.EntityDisplayName,
                        ParentEntityIdentity = parentBySub[subIdx],
                        RootIdIdentity = rootTarget.IdIdentity,
                        RootIdColumn = rootTarget.IdColumn,
                        RootIdColumns = rootTarget.IdColumns,
                        RootIdAccessor = rootTarget.IdAccessor,
                        IsTenantScoped = rootTarget.IsTenantScoped,
                        RootTenant = rootTarget.Tenant,
                        RootPersistence = rootTarget.Persistence,
                        RootIdDisplay = rootTarget.IdDisplay,
                        HierarchyColumnNames = allColumns,
                        RootLentColumns = rootTarget.LentColumns,
                        HierarchyUnlentColumns = allUnlent,
                    },
                };
            }
        }

        var output = new MappingResult[results.Length];

        for (var i = 0; i < results.Length; i++)
        {
            var item = results[i];
            var diagnostics =
                added[i].Count == 0
                    ? item.Diagnostics
                    : EquatableArray.From(item.Diagnostics.Concat(added[i]));

            output[i] = rejected[i]
                ? item with
                {
                    Map = null,
                    Subclass = null,
                    Diagnostics = diagnostics,
                    OrphanAncestors = orphans[i],
                }
                : item with
                {
                    Diagnostics = diagnostics,
                };
        }

        return EquatableArray.From(output);
    }

    /// <summary>
    /// Referenced-assembly fallback lookup run ONLY for orphaned subclasses (ADR-0034 §1.2):
    /// returns the display name of the root <c>ClassMapping</c> in a referenced assembly when one
    /// maps an ancestor of the orphan, or <see langword="null"/> otherwise.
    /// </summary>
    public static string? FindCrossAssemblyRoot(
        EquatableArray<string> ancestorIdentities,
        Compilation compilation
    )
    {
        if (ancestorIdentities.Count == 0)
        {
            return null;
        }

        var ancestors = new HashSet<string>(ancestorIdentities, StringComparer.Ordinal);

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            if (
                assembly.Name.StartsWith("System", StringComparison.Ordinal)
                || assembly.Name == "mscorlib"
                || assembly.Name == "netstandard"
                || assembly.Name == "Torpor"
            )
            {
                continue;
            }

            if (FindInNamespace(assembly.GlobalNamespace, ancestors) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static string? FindInNamespace(INamespaceSymbol @namespace, HashSet<string> ancestors)
    {
        foreach (var type in @namespace.GetTypeMembers())
        {
            if (
                !type.IsAbstract
                && !type.IsGenericType
                && type.BaseType is { } baseType
                && TorporNames.IsClassMapping(baseType)
                && baseType.TypeArguments.Length == 1
                && baseType.TypeArguments[0] is INamedTypeSymbol entity
                && ancestors.Contains(ClrIdentity.KeyOf(entity))
            )
            {
                return TypeDisplay.Readable(type);
            }
        }

        foreach (var child in @namespace.GetNamespaceMembers())
        {
            if (FindInNamespace(child, ancestors) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static List<SubclassMap> BuildChain(
        SubclassMap leaf,
        Dictionary<int, string> parentBySub,
        List<int> subIndices,
        MappingResult[] results,
        Dictionary<string, SubclassMap> subByEntity
    )
    {
        var indexByEntity = subIndices.ToDictionary(
            idx => results[idx].EntityIdentity,
            idx => idx,
            StringComparer.Ordinal
        );

        var chain = new List<SubclassMap>();
        var current = leaf;

        while (true)
        {
            chain.Add(current);

            if (
                !indexByEntity.TryGetValue(current.EntityIdentity, out var idx)
                || !parentBySub.TryGetValue(idx, out var parentId)
                || !subByEntity.TryGetValue(parentId, out var parent)
            )
            {
                break;
            }

            current = parent;
        }

        chain.Reverse();

        return chain;
    }

    private static void RejectHierarchy(int rootIndex, List<int> subIndices, bool[] rejected)
    {
        rejected[rootIndex] = true;

        foreach (var subIdx in subIndices)
        {
            rejected[subIdx] = true;
        }
    }

    private static void AddIndex(Dictionary<string, List<int>> map, string key, int index)
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }

        list.Add(index);
    }

    private static void AddDiagnostic(
        List<PipelineDiagnostic> diagnostics,
        DiagnosticDescriptor descriptor,
        SourceSpan? span,
        params string[] arguments
    ) =>
        diagnostics.Add(
            PipelineDiagnostic.OfSpan(descriptor, span, EquatableArray.From(arguments))
        );
}
