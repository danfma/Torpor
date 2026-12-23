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
        var state = new ResolutionState([.. read]);

        IndexMappings(state);
        RejectDuplicateHierarchyMappings(state);
        AttachSubclasses(state);
        RecordRejectedSubclassAncestors(state);
        ValidateHierarchies(state);

        return BuildOutput(state);
    }

    /// <summary>
    /// Collects the <see cref="MappedEntities"/> view consumed by <see cref="ReferenceResolver"/>,
    /// shared by both <see cref="MappingPipeline"/> and <see cref="MappedFields"/>.
    /// </summary>
    public static MappedEntities EntitiesOf(IEnumerable<MappingResult> hierarchies)
    {
        var targets = new List<ReferenceTarget>();
        var rejected = new List<string>();
        var results = hierarchies.ToList();
        var withRows = IdentitiesWithRows(results);
        var aboveLost = IdentitiesAboveLostSubtypes(results);

        foreach (var result in results)
        {
            if (result.Map is { } map)
            {
                targets.Add(map.AsTarget);
            }
            else if (result.Subclass is { } sub)
            {
                if (withRows.Contains(sub.EntityIdentity))
                {
                    targets.Add(sub.AsTarget);
                }
                else if (aboveLost.Contains(sub.EntityIdentity))
                {
                    rejected.Add(sub.EntityIdentity);
                }
            }
            else
            {
                rejected.Add(result.EntityIdentity);
            }
        }

        return new MappedEntities(EquatableArray.From(targets), EquatableArray.From(rejected));
    }

    /// <summary>The subclasses a row can be of: the concrete ones and what they derive from.</summary>
    private static HashSet<string> IdentitiesWithRows(IEnumerable<MappingResult> results) =>
        new(
            results
                .Select(result => result.Subclass)
                .OfType<SubclassMap>()
                .Where(subclass => subclass.HasRowsOfItsOwn)
                .SelectMany(subclass =>
                    subclass.AncestorIdentities.Prepend(subclass.EntityIdentity)
                )
        );

    /// <summary>
    /// What a rejected subclass derives from. A lost one may be what gives an abstract class above
    /// it its rows, so that class is rejected quietly rather than reported as not mapped.
    /// </summary>
    private static HashSet<string> IdentitiesAboveLostSubtypes(
        IEnumerable<MappingResult> results
    ) =>
        new(
            results
                .Where(result => result.IsSubclass && result.Subclass is null)
                .SelectMany(result => result.AncestorIdentities)
        );

    /// <summary>
    /// Resolves references for every mapping and propagates any post-resolution rejection across
    /// its TPH hierarchy in one value-equal pass (avoids chaining Roslyn <c>Combine</c>/<c>Collect</c>
    /// barriers over wide hierarchies).
    /// </summary>
    public static EquatableArray<MappingResult> ResolveReferencesAndPropagate(
        EquatableArray<MappingResult> hierarchies,
        ReferenceTypeModel referenceType
    )
    {
        var entities = EntitiesOf(hierarchies);
        var resolved = new MappingResult[hierarchies.Count];

        for (var i = 0; i < hierarchies.Count; i++)
        {
            resolved[i] = ReferenceResolver.Resolve(hierarchies[i], entities, referenceType);
        }

        return ValidateAcrossMappings(hierarchies, EquatableArray.From(resolved), entities);
    }

    /// <summary>
    /// The checks that need every mapping, after references are resolved: one sequence for the
    /// pipeline and the <see cref="MappedFields"/> suppressor, which must accept the same mappings.
    /// </summary>
    public static EquatableArray<MappingResult> ValidateAcrossMappings(
        EquatableArray<MappingResult> hierarchies,
        EquatableArray<MappingResult> resolved,
        MappedEntities entities
    )
    {
        var validated = ElementTableResolver.Validate(resolved);

        // Before the many-to-many resolver: a side in a hierarchy is refused for that, not for what
        // its counterpart there could not declare.
        var supported = ManyToManyHierarchyRefusal.Reject(hierarchies, [.. validated]);
        var joined = ManyToManyResolver.Validate(EquatableArray.From(supported), entities);

        return HierarchyModelPass.Apply(PropagateRejections([.. joined]));
    }

    /// <summary>
    /// Propagates any post-<see cref="ReferenceResolver"/> rejection of a TPH root or subclass to
    /// the entire hierarchy so a half-valid hierarchy never reaches emission or field suppression.
    /// </summary>
    public static EquatableArray<MappingResult> PropagateRejections(
        ImmutableArray<MappingResult> resolved
    )
    {
        var invalidatedRoots = new HashSet<string>(StringComparer.Ordinal);

        foreach (var result in resolved)
        {
            if (
                result.HierarchyRootIdentity is { } rootId
                && result.Map is null
                && result.Subclass is null
            )
            {
                invalidatedRoots.Add(rootId);
            }
        }

        if (invalidatedRoots.Count == 0)
        {
            return EquatableArray.From(resolved);
        }

        var output = new MappingResult[resolved.Length];

        for (var i = 0; i < resolved.Length; i++)
        {
            var result = resolved[i];

            output[i] =
                result.HierarchyRootIdentity is { } rootId && invalidatedRoots.Contains(rootId)
                    ? result with
                    {
                        Map = null,
                        Subclass = null,
                    }
                    : result;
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
                assembly.Name == "System"
                || assembly.Name.StartsWith("System.", StringComparison.Ordinal)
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

    private static void IndexMappings(ResolutionState state)
    {
        for (var i = 0; i < state.Results.Length; i++)
        {
            var item = state.Results[i];

            if (item.IsSubclass)
            {
                AddIndex(state.SubclassesByEntity, item.EntityIdentity, i);

                if (item.Subclass is null)
                {
                    state.Rejected[i] = true;
                    state.RejectedSubclasses.Add(item.EntityIdentity);
                }
            }
            else
            {
                AddIndex(state.ClassesByEntity, item.EntityIdentity, i);

                if (item.Map is null)
                {
                    state.Rejected[i] = true;
                    state.RejectedRoots.Add(item.EntityIdentity);
                }
            }
        }
    }

    /// <summary>
    /// TORP0156: entity has both <c>ClassMapping</c> and <c>SubclassMapping</c>, or multiple
    /// <c>SubclassMapping</c> classes.
    /// </summary>
    private static void RejectDuplicateHierarchyMappings(ResolutionState state)
    {
        foreach (var pair in state.SubclassesByEntity)
        {
            var entityId = pair.Key;
            var subIndices = pair.Value;
            var hasClass = state.ClassesByEntity.TryGetValue(entityId, out var classIndices);

            if (subIndices.Count <= 1 && !hasClass)
            {
                continue;
            }

            var involved = hasClass ? classIndices!.Concat(subIndices).ToList() : subIndices;

            var names = string.Join(
                ", ",
                involved
                    .Select(idx =>
                        state.Results[idx].MappingMetadataName
                        ?? state.Results[idx].MappingName
                        ?? ""
                    )
                    .OrderBy(name => name, StringComparer.Ordinal)
            );

            var display = state.Results[involved[0]].EntityDisplayName ?? entityId;

            foreach (var idx in involved)
            {
                AddDiagnostic(
                    state.Added[idx],
                    MappingDiagnostics.DuplicateHierarchyMapping,
                    state.Results[idx].DeclarationSpan,
                    display,
                    names
                );

                state.Rejected[idx] = true;

                if (state.Results[idx].IsSubclass)
                {
                    state.RejectedSubclasses.Add(state.Results[idx].EntityIdentity);
                }
                else
                {
                    state.RejectedRoots.Add(state.Results[idx].EntityIdentity);
                }
            }
        }
    }

    /// <summary>
    /// Pass 2 (order-independent): walks every ancestor up to the nearest <c>ClassMapping</c> root,
    /// checking every intermediate ancestor for rejections regardless of syntax-tree order.
    /// </summary>
    private static void AttachSubclasses(ResolutionState state)
    {
        // Snapshot Pass-1 rejections so classification never depends on iteration order.
        var initialRejectedSubclasses = new HashSet<string>(
            state.RejectedSubclasses,
            StringComparer.Ordinal
        );

        for (var i = 0; i < state.Results.Length; i++)
        {
            var item = state.Results[i];

            if (!item.IsSubclass || state.Rejected[i] || item.Subclass is not { } sub)
            {
                continue;
            }

            var matchedRootIndex = -1;
            var matchedRejectedRoot = false;
            var hasRejectedSubAncestor = false;
            string? nearestParent = null;

            foreach (var ancestor in sub.AncestorIdentities)
            {
                if (state.SubclassesByEntity.ContainsKey(ancestor))
                {
                    nearestParent ??= ancestor;

                    if (initialRejectedSubclasses.Contains(ancestor))
                    {
                        hasRejectedSubAncestor = true;
                    }
                }

                if (state.ClassesByEntity.TryGetValue(ancestor, out var rootIndices))
                {
                    var isDuplicateRoot = rootIndices.Count > 1;

                    if (
                        isDuplicateRoot
                        || rootIndices.Any(idx =>
                            state.RejectedRoots.Contains(state.Results[idx].EntityIdentity)
                        )
                    )
                    {
                        matchedRejectedRoot = true;
                        state.RootHasRejectedSubclass.Add(ancestor);
                    }
                    else
                    {
                        matchedRootIndex = rootIndices[0];
                        nearestParent ??= state.Results[matchedRootIndex].EntityIdentity;
                    }

                    break;
                }
            }

            if (matchedRejectedRoot)
            {
                state.Rejected[i] = true;
                state.RejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            if (matchedRootIndex < 0)
            {
                if (!hasRejectedSubAncestor)
                {
                    state.Orphans[i] = sub.AncestorIdentities;
                }

                state.Rejected[i] = true;
                state.RejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            if (hasRejectedSubAncestor)
            {
                state.RootHasRejectedSubclass.Add(state.Results[matchedRootIndex].EntityIdentity);
                state.Rejected[i] = true;
                state.RejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            var rootMap = state.Results[matchedRootIndex].Map!;

            if (rootMap.Discriminator is null)
            {
                AddDiagnostic(
                    state.Added[i],
                    MappingDiagnostics.SubclassRootHasNoDiscriminator,
                    item.DeclarationSpan,
                    sub.EntityDisplayName,
                    rootMap.EntityDisplayName
                );

                state.Rejected[i] = true;
                state.RejectedSubclasses.Add(sub.EntityIdentity);

                continue;
            }

            state.ParentBySub[i] = nearestParent!;
            state.HierarchyRootByIndex[i] = rootMap.EntityIdentity;

            if (!state.AttachedByRoot.TryGetValue(matchedRootIndex, out var list))
            {
                state.AttachedByRoot[matchedRootIndex] = list = [];
            }

            list.Add(i);
        }
    }

    private static void RecordRejectedSubclassAncestors(ResolutionState state)
    {
        for (var i = 0; i < state.Results.Length; i++)
        {
            var item = state.Results[i];

            if (!item.IsSubclass || !state.Rejected[i] || item.AncestorIdentities.Count == 0)
            {
                continue;
            }

            foreach (var ancestor in item.AncestorIdentities)
            {
                if (state.ClassesByEntity.ContainsKey(ancestor))
                {
                    state.RootHasRejectedSubclass.Add(ancestor);

                    break;
                }
            }
        }
    }

    private static void ValidateHierarchies(ResolutionState state)
    {
        for (var i = 0; i < state.Results.Length; i++)
        {
            var item = state.Results[i];

            if (item.IsSubclass || state.Rejected[i] || item.Map is not { IsTph: true } rootMap)
            {
                continue;
            }

            // Leave duplicate ClassMapping<TRoot> entries intact (and unlinked from
            // HierarchyRootByIndex) so a ReferenceResolver failure on one cannot wipe the other
            // before TORP0023 is reported.
            if (state.ClassesByEntity[rootMap.EntityIdentity].Count > 1)
            {
                continue;
            }

            state.HierarchyRootByIndex[i] = rootMap.EntityIdentity;

            ValidateHierarchy(state, i, item, rootMap);
        }
    }

    private static void ValidateHierarchy(
        ResolutionState state,
        int rootIndex,
        MappingResult rootItem,
        EntityMap rootMap
    )
    {
        var subIndices = state.AttachedByRoot.TryGetValue(rootIndex, out var found)
            ? found
                .OrderBy(
                    idx => state.Results[idx].Subclass!.MappingMetadataName,
                    StringComparer.Ordinal
                )
                .ToList()
            : [];

        var disc = rootMap.Discriminator!;

        if (!ValidateConcreteCount(state, rootIndex, rootItem, rootMap, subIndices))
        {
            RejectHierarchy(rootIndex, subIndices, state.Rejected);

            return;
        }

        var invalid = false;

        if (!rootItem.IsAbstract && rootMap.DiscriminatorValue is { } rootValue)
        {
            invalid |= !ValidateDiscriminatorValue(
                state.Added[rootIndex],
                disc,
                rootValue,
                rootMap.EntityDisplayName,
                rootItem.DeclarationSpan
            );
        }

        invalid |= !ValidateSubclassDiscriminatorValues(state, disc, subIndices);
        invalid |= !ValidateDuplicateDiscriminatorValues(
            state,
            rootIndex,
            rootItem,
            rootMap,
            subIndices
        );

        var columnClaims = CollectColumnClaims(state, rootIndex, rootMap, disc, subIndices);
        invalid |= !ValidateDuplicateColumns(state, rootIndex, rootMap, columnClaims);

        var subByEntity = subIndices.ToDictionary(
            idx => state.Results[idx].EntityIdentity,
            idx => state.Results[idx].Subclass!,
            StringComparer.Ordinal
        );
        var indexByEntity = subIndices.ToDictionary(
            idx => state.Results[idx].EntityIdentity,
            idx => idx,
            StringComparer.Ordinal
        );

        invalid |= !ValidateChainMemberNames(
            state,
            rootIndex,
            rootMap,
            subIndices,
            subByEntity,
            indexByEntity
        );

        invalid |= !ValidateColumnsAreStored(
            state,
            rootMap,
            subIndices,
            subByEntity,
            indexByEntity
        );

        invalid |= !ValidateSubclassElementBags(state, rootMap, subIndices);

        if (invalid)
        {
            RejectHierarchy(rootIndex, subIndices, state.Rejected);

            return;
        }

        ReportImmutableOrphanDeletions(state, rootMap, subIndices);

        FinalizeHierarchy(
            state,
            rootIndex,
            rootItem,
            rootMap,
            subIndices,
            columnClaims,
            subByEntity,
            indexByEntity
        );
    }

    private static bool ValidateConcreteCount(
        ResolutionState state,
        int rootIndex,
        MappingResult rootItem,
        EntityMap rootMap,
        List<int> subIndices
    )
    {
        var concreteCount =
            (!rootItem.IsAbstract ? 1 : 0)
            + subIndices.Count(idx => !state.Results[idx].IsAbstract);

        if (concreteCount == 0)
        {
            if (!state.RootHasRejectedSubclass.Contains(rootMap.EntityIdentity))
            {
                AddDiagnostic(
                    state.Added[rootIndex],
                    MappingDiagnostics.HierarchyHasNoConcreteType,
                    rootItem.DeclarationSpan,
                    rootMap.EntityDisplayName
                );
            }

            return false;
        }

        if (concreteCount > MaxConcreteTypes)
        {
            AddDiagnostic(
                state.Added[rootIndex],
                MappingDiagnostics.TooManyConcreteSubtypes,
                rootItem.DeclarationSpan,
                rootMap.EntityDisplayName,
                concreteCount.ToString(CultureInfo.InvariantCulture)
            );

            return false;
        }

        return true;
    }

    private static bool ValidateSubclassDiscriminatorValues(
        ResolutionState state,
        DiscriminatorSpec disc,
        List<int> subIndices
    )
    {
        var valid = true;

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;

            if (sub.IsAbstract)
            {
                continue;
            }

            if (sub.DiscriminatorValue is not { } value)
            {
                AddDiagnostic(
                    state.Added[subIdx],
                    MappingDiagnostics.MissingDiscriminatorValue,
                    state.Results[subIdx].DeclarationSpan,
                    sub.EntityDisplayName
                );

                state.Rejected[subIdx] = true;
                valid = false;

                continue;
            }

            if (
                !ValidateDiscriminatorValue(
                    state.Added[subIdx],
                    disc,
                    value,
                    sub.EntityDisplayName,
                    state.Results[subIdx].DeclarationSpan
                )
            )
            {
                state.Rejected[subIdx] = true;
                valid = false;
            }
        }

        return valid;
    }

    /// <summary>
    /// The value of a concrete type is of the discriminator's type (TORP0160) and, for an enum, one
    /// the column stores (TORP0169): the converter runs in the static initialiser of the generated
    /// persistence, so a value it refuses would fail the whole mapping at startup.
    /// </summary>
    private static bool ValidateDiscriminatorValue(
        List<PipelineDiagnostic> diagnostics,
        DiscriminatorSpec disc,
        DiscriminatorValueSpec value,
        string entityDisplayName,
        SourceSpan? declaration
    )
    {
        if (value.ValueTypeIdentity != disc.TypeIdentity)
        {
            AddDiagnostic(
                diagnostics,
                MappingDiagnostics.InvalidDiscriminatorValue,
                value.Call ?? declaration,
                entityDisplayName,
                disc.TypeDisplay
            );

            return false;
        }

        if (disc.EnumStorage?.RefusalOf(value.EnumValue) is { } refusal)
        {
            AddDiagnostic(
                diagnostics,
                MappingDiagnostics.UnstorableDiscriminatorValue,
                value.Call ?? declaration,
                entityDisplayName,
                $"{value.Display} {refusal}"
            );

            return false;
        }

        return true;
    }

    private static bool ValidateDuplicateDiscriminatorValues(
        ResolutionState state,
        int rootIndex,
        MappingResult rootItem,
        EntityMap rootMap,
        List<int> subIndices
    )
    {
        var values =
            new List<(int ResultIndex, string EntityDisplay, DiscriminatorValueSpec Value)>();

        if (!rootItem.IsAbstract && rootMap.DiscriminatorValue is { } rootValue)
        {
            values.Add((rootIndex, rootMap.EntityDisplayName, rootValue));
        }

        foreach (var subIdx in subIndices)
        {
            if (
                !state.Rejected[subIdx]
                && state.Results[subIdx].Subclass
                    is { IsAbstract: false, DiscriminatorValue: { } subValue } sub
            )
            {
                values.Add((subIdx, sub.EntityDisplayName, subValue));
            }
        }

        var valid = true;

        foreach (
            var group in values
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
                    state.Added[entry.ResultIndex],
                    MappingDiagnostics.DuplicateDiscriminatorValue,
                    entry.Value.Call ?? state.Results[entry.ResultIndex].DeclarationSpan,
                    entry.Value.Display,
                    rootMap.EntityDisplayName,
                    entities
                );

                state.Rejected[entry.ResultIndex] = true;
            }

            valid = false;
        }

        return valid;
    }

    private static List<(
        int ResultIndex,
        string ColumnName,
        string OwnerDisplay
    )> CollectColumnClaims(
        ResolutionState state,
        int rootIndex,
        EntityMap rootMap,
        DiscriminatorSpec disc,
        List<int> subIndices
    )
    {
        var claims = new List<(int ResultIndex, string ColumnName, string OwnerDisplay)>
        {
            (rootIndex, disc.ColumnName, $"discriminator on '{rootMap.EntityDisplayName}'"),
        };

        foreach (var column in rootMap.Columns)
        {
            claims.Add((rootIndex, column.ColumnName, rootMap.EntityDisplayName));
        }

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;

            foreach (var column in sub.Members.SelectMany(member => member.Columns))
            {
                claims.Add((subIdx, column.ColumnName, sub.EntityDisplayName));
            }
        }

        return claims;
    }

    private static bool ValidateDuplicateColumns(
        ResolutionState state,
        int rootIndex,
        EntityMap rootMap,
        List<(int ResultIndex, string ColumnName, string OwnerDisplay)> columnClaims
    )
    {
        var valid = true;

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
                    .Where(idx => idx != rootIndex)
            )
            {
                AddDiagnostic(
                    state.Added[subIdx],
                    MappingDiagnostics.DuplicateHierarchyColumn,
                    state.Results[subIdx].DeclarationSpan,
                    group.First().ColumnName,
                    rootMap.EntityDisplayName,
                    owners
                );

                state.Rejected[subIdx] = true;
            }

            valid = false;
        }

        return valid;
    }

    private static bool ValidateChainMemberNames(
        ResolutionState state,
        int rootIndex,
        EntityMap rootMap,
        List<int> subIndices,
        Dictionary<string, SubclassMap> subByEntity,
        Dictionary<string, int> indexByEntity
    )
    {
        var valid = true;

        foreach (var subIdx in subIndices)
        {
            if (state.Rejected[subIdx])
            {
                continue;
            }

            var sub = state.Results[subIdx].Subclass!;
            var chain = BuildChain(sub, state.ParentBySub, subByEntity, indexByEntity);
            var taggedNames = new List<(int OwnerIndex, string Name)>();

            foreach (
                var name in rootMap
                    .Members.SelectMany(member => member.AccessorNames)
                    .Concat(rootMap.Collections.SelectMany(collection => collection.AccessorNames))
                    .Concat(rootMap.ElementCollections.SelectMany(bag => bag.AccessorNames))
                    .Concat(rootMap.ManyToMany.Select(collection => collection.Name))
            )
            {
                taggedNames.Add((rootIndex, name));
            }

            foreach (var node in chain)
            {
                var nodeIdx = indexByEntity[node.EntityIdentity];

                foreach (
                    var name in node
                        .Members.SelectMany(member => member.AccessorNames)
                        .Concat(node.Collections.SelectMany(collection => collection.AccessorNames))
                        .Concat(node.ElementCollections.SelectMany(bag => bag.AccessorNames))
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
                    state.Added[subIdx],
                    MappingDiagnostics.DuplicateMember,
                    state.Results[subIdx].DeclarationSpan,
                    string.Join(", ", group.Select(entry => $"'{entry.Name}'"))
                );

                state.Rejected[subIdx] = true;
                valid = false;
            }
        }

        return valid;
    }

    /// <summary>
    /// What an element collection of a subtype needs of its owner comes from the root: its key, its
    /// tenant and its version.
    /// </summary>
    private static bool ValidateSubclassElementBags(
        ResolutionState state,
        EntityMap rootMap,
        List<int> subIndices
    )
    {
        var valid = true;

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;

            var owner = new ElementBagOwner(
                sub.EntityName,
                sub.EntityDisplayName,
                rootMap.Identity.Columns.Count,
                rootMap.Tenant?.Columns[0].ColumnName,
                rootMap.Version is not null,
                rootMap.IsMutable
            );

            foreach (var bag in sub.ElementCollections)
            {
                valid &= ElementBagOwnerRules.ValidateInherited(
                    owner,
                    bag,
                    (descriptor, arguments) =>
                        AddDiagnostic(state.Added[subIdx], descriptor, bag.Call, arguments)
                );
            }
        }

        return valid;
    }

    /// <summary>
    /// The runtime refuses a shape with subtype columns when no concrete type inserts one, which is
    /// the case when only abstract types with no concrete type below them map columns (TORP0167).
    /// A hierarchy that lost a subtype is not judged: the lost one may be what stores them.
    /// </summary>
    private static bool ValidateColumnsAreStored(
        ResolutionState state,
        EntityMap rootMap,
        List<int> subIndices,
        Dictionary<string, SubclassMap> subByEntity,
        Dictionary<string, int> indexByEntity
    )
    {
        var someTypeStoresColumns = subIndices.Any(idx =>
            !state.Results[idx].IsAbstract
            && BuildChain(
                    state.Results[idx].Subclass!,
                    state.ParentBySub,
                    subByEntity,
                    indexByEntity
                )
                .Any(node => node.Members.Count > 0)
        );

        if (someTypeStoresColumns || state.RootHasRejectedSubclass.Contains(rootMap.EntityIdentity))
        {
            return true;
        }

        var valid = true;

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;

            if (sub.Members.Count == 0)
            {
                continue;
            }

            AddDiagnostic(
                state.Added[subIdx],
                MappingDiagnostics.HierarchyColumnsNeverStored,
                state.Results[subIdx].DeclarationSpan,
                sub.EntityDisplayName
            );

            valid = false;
        }

        return valid;
    }

    private static void ReportImmutableOrphanDeletions(
        ResolutionState state,
        EntityMap rootMap,
        List<int> subIndices
    )
    {
        if (rootMap.IsMutable)
        {
            return;
        }

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;

            foreach (var entry in sub.OrphanDeletingCollections)
            {
                AddDiagnostic(
                    state.Added[subIdx],
                    MappingDiagnostics.ImmutableOrphanDeletion,
                    entry.Call ?? state.Results[subIdx].DeclarationSpan,
                    sub.EntityName,
                    entry.FieldName
                );
            }
        }
    }

    private static void FinalizeHierarchy(
        ResolutionState state,
        int rootIndex,
        MappingResult rootItem,
        EntityMap rootMap,
        List<int> subIndices,
        List<(int ResultIndex, string ColumnName, string OwnerDisplay)> columnClaims,
        Dictionary<string, SubclassMap> subByEntity,
        Dictionary<string, int> indexByEntity
    )
    {
        var allColumns = EquatableArray.From(
            columnClaims.Select(claim => claim.ColumnName).Distinct(StringComparer.Ordinal)
        );

        var allUnlent = EquatableArray.From(
            rootMap
                .Members.Where(member => member.RefusesToLend)
                .Concat(
                    subIndices.SelectMany(idx =>
                        state.Results[idx].Subclass!.Members.Where(member => member.RefusesToLend)
                    )
                )
                .SelectMany(member => member.Columns)
                .Select(column => column.ColumnName)
                .Distinct(StringComparer.Ordinal)
        );

        var withRows = IdentitiesWithRows(subIndices.Select(idx => state.Results[idx]));

        // No row is of a type without rows, so its references order no flush and close no cycle.
        var allReferences = EquatableArray.From(
            rootMap
                .References.Concat(
                    subIndices
                        .Select(idx => state.Results[idx].Subclass!)
                        .Where(sub => withRows.Contains(sub.EntityIdentity))
                        .SelectMany(sub => sub.References)
                )
                .Select(member => member.Reference!.TargetIdentity)
                .Distinct(StringComparer.Ordinal)
        );

        var finalizedRoot = rootMap with
        {
            IsHierarchyComplete = !state.RootHasRejectedSubclass.Contains(rootMap.EntityIdentity),
            SubclassIdentities = EquatableArray.From(
                subIndices.Select(idx => state.Results[idx].EntityIdentity)
            ),
            HierarchyColumnNames = allColumns,
            HierarchyUnlentColumns = allUnlent,
            HierarchyReferences = allReferences,
        };

        var rootTarget = finalizedRoot.AsTarget;
        var hasComponentId = finalizedRoot.Identity.Kind == MemberKind.ComponentId;

        state.Results[rootIndex] = rootItem with { Map = finalizedRoot };

        foreach (var subIdx in subIndices)
        {
            var sub = state.Results[subIdx].Subclass!;
            var chain = BuildChain(sub, state.ParentBySub, subByEntity, indexByEntity);

            var ancestorMembers = EquatableArray.From(
                finalizedRoot.Members.Concat(chain.Take(chain.Count - 1).SelectMany(s => s.Members))
            );
            var ancestorCollections = EquatableArray.From(
                finalizedRoot.Collections.Concat(
                    chain.Take(chain.Count - 1).SelectMany(s => s.Collections)
                )
            );

            var ancestorElementCollections = EquatableArray.From(
                finalizedRoot.ElementCollections.Concat(
                    chain.Take(chain.Count - 1).SelectMany(s => s.ElementCollections)
                )
            );

            var rootInfo = new HierarchyRoot(
                finalizedRoot.EntityIdentity,
                finalizedRoot.EntityDisplayName,
                rootTarget.IdIdentity,
                rootTarget.IdColumn,
                rootTarget.IdColumns,
                rootTarget.IdAccessor,
                rootTarget.IsTenantScoped,
                rootTarget.Tenant,
                rootTarget.Persistence,
                rootTarget.IdDisplay,
                allColumns,
                rootTarget.LentColumns,
                allUnlent,
                allReferences,
                ancestorMembers,
                ancestorCollections,
                ancestorElementCollections,
                finalizedRoot.IsMutable,
                hasComponentId
            );

            state.Results[subIdx] = state.Results[subIdx] with
            {
                Subclass = sub with
                {
                    ParentEntityIdentity = state.ParentBySub[subIdx],
                    Root = rootInfo,
                },
            };
        }
    }

    private static EquatableArray<MappingResult> BuildOutput(ResolutionState state)
    {
        var output = new MappingResult[state.Results.Length];

        for (var i = 0; i < state.Results.Length; i++)
        {
            var item = state.Results[i];
            var diagnostics =
                state.Added[i].Count == 0
                    ? item.Diagnostics
                    : EquatableArray.From(item.Diagnostics.Concat(state.Added[i]));

            output[i] = state.Rejected[i]
                ? item with
                {
                    Map = null,
                    Subclass = null,
                    Diagnostics = diagnostics,
                    OrphanAncestors = state.Orphans[i],
                    HierarchyRootIdentity = state.HierarchyRootByIndex[i],
                }
                : item with
                {
                    Diagnostics = diagnostics,
                    HierarchyRootIdentity = state.HierarchyRootByIndex[i],
                };
        }

        return EquatableArray.From(output);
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
        Dictionary<string, SubclassMap> subByEntity,
        Dictionary<string, int> indexByEntity
    )
    {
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

    private sealed class ResolutionState(MappingResult[] results)
    {
        public MappingResult[] Results { get; } = results;

        public List<PipelineDiagnostic>[] Added { get; } =
        [.. results.Select(_ => new List<PipelineDiagnostic>())];

        public bool[] Rejected { get; } = new bool[results.Length];

        public EquatableArray<string>[] Orphans { get; } =
            new EquatableArray<string>[results.Length];

        public string?[] HierarchyRootByIndex { get; } = new string?[results.Length];

        public Dictionary<string, List<int>> ClassesByEntity { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, List<int>> SubclassesByEntity { get; } =
            new(StringComparer.Ordinal);

        public HashSet<string> RejectedRoots { get; } = new(StringComparer.Ordinal);

        public HashSet<string> RejectedSubclasses { get; } = new(StringComparer.Ordinal);

        public Dictionary<int, List<int>> AttachedByRoot { get; } = [];

        public Dictionary<int, string> ParentBySub { get; } = [];

        public HashSet<string> RootHasRejectedSubclass { get; } = new(StringComparer.Ordinal);
    }
}
