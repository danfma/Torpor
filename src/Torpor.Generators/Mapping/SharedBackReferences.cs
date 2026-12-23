using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// TORP0037 within a table-per-hierarchy mapping (ADR-0034, §4.2): two inverse collections of one
/// owner load the same rows when they read the same key and one member type includes the other.
/// Three places each decide part of it: the reader, between collections of one member type that one
/// mapping declares; <see cref="ReferenceResolver"/>, between those of related member types of one
/// mapping; and <see cref="HierarchySubtypeChecks"/>, between a subtype's and an inherited one. The
/// rule the runtime applies is <c>CollectionEdges.RequireNewBackReference</c>.
/// </summary>
internal static class SharedBackReferences
{
    /// <summary>
    /// Adds TORP0037 for the collections of one mapping whose member types differ; the reader
    /// reports those of one member type.
    /// </summary>
    public static bool ReportSharedBackReferences(
        EquatableArray<CollectionMap> collections,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var shared = (
            from first in collections
            from second in collections
            where
                first.Index < second.Index
                && first.ChildIdentity != second.ChildIdentity
                && Between(first, second)
            select Report(first, second, second.Call)
        ).ToList();

        diagnostics.AddRange(shared);

        return shared.Count > 0;
    }

    public static bool Between(CollectionMap first, CollectionMap second) =>
        !first.IsKeyOwning
        && !second.IsKeyOwning
        && Related(first, second)
        && first.InverseColumns.SequenceEqual(second.InverseColumns);

    public static PipelineDiagnostic Report(
        CollectionMap first,
        CollectionMap second,
        SourceSpan? span
    ) =>
        PipelineDiagnostic.OfSpan(
            MappingDiagnostics.CollectionsShareInverse,
            span,
            EquatableArray.From([
                $"'{first.FieldName}', '{second.FieldName}'",
                second.InverseField!,
                second.ChildDisplay,
            ])
        );

    private static bool Related(CollectionMap first, CollectionMap second) =>
        first.ChildIdentity == second.ChildIdentity
        || first.ChildLineage.Contains(second.ChildIdentity)
        || second.ChildLineage.Contains(first.ChildIdentity);
}
