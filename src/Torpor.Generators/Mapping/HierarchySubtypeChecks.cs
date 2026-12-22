using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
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
    /// by identity, and decides from their severity whether the hierarchy gets code.
    /// </summary>
    /// <returns><see langword="false"/> when an error leaves the hierarchy without code.</returns>
    public static bool ReportAndValidate(
        EntityMap root,
        HierarchyModel model,
        MappingResult[] results,
        IReadOnlyDictionary<string, int> positions
    )
    {
        var names = new HierarchyNameConflicts(root, model);
        var valid = true;

        foreach (var subtype in model.Subtypes)
        {
            var position = positions[subtype.EntityIdentity];
            var result = results[position];

            var found = subtype.HasRows
                ? NameConflictsOf(names, subtype, result.DeclarationSpan)
                    .Concat(SharedBackReferencesOf(root, model, subtype))
                    .ToList()
                : [NeverRegistered(result)];

            if (found.Count == 0)
            {
                continue;
            }

            valid &= found.All(diagnostic =>
                diagnostic.Descriptor.DefaultSeverity != DiagnosticSeverity.Error
            );

            results[position] = result with
            {
                Diagnostics = EquatableArray.From(result.Diagnostics.Concat(found)),
            };
        }

        return valid;
    }

    /// <summary>Collections the subtype declares over a key an inherited collection already loads by.</summary>
    private static IEnumerable<PipelineDiagnostic> SharedBackReferencesOf(
        EntityMap root,
        HierarchyModel model,
        HierarchySubtype subtype
    )
    {
        var inherited = model
            .Collections.Where(collection =>
                collection.DeclaringIdentity != subtype.EntityIdentity
                && (
                    collection.DeclaringIdentity == root.EntityIdentity
                    || subtype.ChainIdentities.Contains(collection.DeclaringIdentity)
                )
            )
            .Select(collection => collection.Declaration)
            .ToList();

        return from declared in model.Collections
            where declared.DeclaringIdentity == subtype.EntityIdentity
            from other in inherited
            where SharedBackReferences.Between(other, declared.Declaration)
            select SharedBackReferences.Report(
                other,
                declared.Declaration,
                declared.Declaration.Call
            );
    }

    private static PipelineDiagnostic NeverRegistered(MappingResult result) =>
        PipelineDiagnostic.OfSpan(
            MappingDiagnostics.AbstractSubclassNeverRegistered,
            result.DeclarationSpan,
            EquatableArray.From([result.Subclass!.EntityDisplayName])
        );

    private static IEnumerable<PipelineDiagnostic> NameConflictsOf(
        HierarchyNameConflicts names,
        HierarchySubtype subtype,
        SourceSpan? span
    ) =>
        names
            .IntroducedBy(subtype)
            .Select(conflict =>
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.CriteriaMemberConflict,
                    span,
                    EquatableArray.From([conflict.Name, conflict.Source, conflict.Against])
                )
            );
}
