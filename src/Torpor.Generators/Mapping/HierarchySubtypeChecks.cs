using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// What only the laid-out hierarchy can tell about a subtype: whether anything has its rows, and
/// whether the names of its columns class, inherited ones included, are free.
/// </summary>
internal static class HierarchySubtypeChecks
{
    /// <summary>
    /// Adds the diagnostics of the subtypes to their results, each at <paramref name="positions"/>
    /// by identity.
    /// </summary>
    /// <returns><see langword="false"/> when an error leaves the hierarchy without code.</returns>
    public static bool Report(
        EntityMap root,
        HierarchyModel model,
        MappingResult[] results,
        IReadOnlyDictionary<string, int> positions
    )
    {
        var valid = true;

        foreach (var subtype in model.Subtypes)
        {
            var position = positions[subtype.EntityIdentity];
            var result = results[position];

            var found = subtype.HasRows
                ? NameConflicts(root, subtype, result.DeclarationSpan).ToList()
                : [NeverRegistered(result)];

            if (found.Count == 0)
            {
                continue;
            }

            valid &= !subtype.HasRows;

            results[position] = result with
            {
                Diagnostics = EquatableArray.From(result.Diagnostics.Concat(found)),
            };
        }

        return valid;
    }

    private static PipelineDiagnostic NeverRegistered(MappingResult result) =>
        PipelineDiagnostic.OfSpan(
            MappingDiagnostics.AbstractSubclassNeverRegistered,
            result.DeclarationSpan,
            EquatableArray.From([result.Subclass!.EntityDisplayName])
        );

    // The reader checked the subclass's own columns alone, without the root's composite key.
    private static IEnumerable<PipelineDiagnostic> NameConflicts(
        EntityMap root,
        HierarchySubtype subtype,
        SourceSpan? span
    ) =>
        GeneratedNameConflicts
            .Criteria(
                subtype.Mapping.TypeStem,
                root.Identity.Kind == MemberKind.ComponentId,
                GeneratedCodeNames.CriteriaTypeOf(subtype.Mapping.TypeStem),
                subtype.CriteriaColumns
            )
            .Select(conflict =>
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.CriteriaMemberConflict,
                    span,
                    EquatableArray.From([conflict.Name, conflict.Source, conflict.Against])
                )
            );
}
