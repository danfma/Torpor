using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Completes the many-to-one members of one mapping with what only the other mappings of the
/// compilation know (ADR-0008, Decision 1): the target's identifier column, whose type, converter and
/// getter the foreign key shares, and the shape of the reference graph. It reports TORP0028
/// (the target is not mapped), TORP0029 (the identifier type is not the target's) and TORP0031 (the
/// reference closes a cycle); a mapping with any of them is rejected, like one with a blocking
/// diagnostic of the reader.
/// </summary>
internal static class ReferenceResolver
{
    /// <summary>Resolves the references of a mapping; a mapping without references is returned as it is.</summary>
    /// <param name="result">What the reader made of the mapping.</param>
    /// <param name="targets">Every mapped entity of the compilation, as other mappings may reference it.</param>
    /// <returns>The mapping with its references completed, or no map and the diagnostics.</returns>
    public static MappingResult Resolve(
        MappingResult result,
        EquatableArray<ReferenceTarget> targets
    )
    {
        if (result.Map is not { HasReferences: true } map)
        {
            return result;
        }

        var diagnostics = new List<PipelineDiagnostic>();
        var known = new Dictionary<string, ReferenceTarget>();

        foreach (var target in targets)
        {
            // An entity mapped twice is TORP0023's; the first mapping stands for it here.
            if (!known.ContainsKey(target.Identity))
            {
                known.Add(target.Identity, target);
            }
        }

        var members = map
            .Members.Select(member =>
                member.IsReference ? Resolved(member, map, known, diagnostics) : member
            )
            .ToList();

        var all = EquatableArray.From(result.Diagnostics.Concat(diagnostics));

        return diagnostics.Count > 0
            ? new MappingResult(null, all)
            : new MappingResult(map with { Members = EquatableArray.From(members) }, all);
    }

    private static MemberMap Resolved(
        MemberMap member,
        EntityMap map,
        Dictionary<string, ReferenceTarget> known,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var reference = member.Reference!;

        if (!known.TryGetValue(reference.TargetIdentity, out var target))
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceTargetNotMapped,
                reference,
                member.FieldName,
                reference.TargetDisplay
            );

            return member;
        }

        if (reference.IdIdentity != target.IdIdentity)
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceIdentifierMismatch,
                reference,
                member.FieldName,
                reference.TargetDisplay,
                reference.IdDisplay,
                target.IdColumn.FieldTypeDisplay
            );

            return member;
        }

        if (Reaches(target.Identity, map.EntityIdentity, known))
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceCycle,
                reference,
                member.FieldName,
                map.EntityDisplayName,
                reference.TargetDisplay
            );

            return member;
        }

        return member with
        {
            Columns = EquatableArray.From([KeyColumn(member, target)]),
        };
    }

    /// <summary>
    /// The foreign key column: the target's identifier column, read and written the same way, with
    /// the name, the nullability and the snapshot type of the reference.
    /// </summary>
    private static MappedColumn KeyColumn(MemberMap member, ReferenceTarget target)
    {
        var placeholder = member.Columns[0];

        return target.IdColumn with
        {
            Source = ColumnSource.Field,
            Name = placeholder.Name,
            FieldName = placeholder.FieldName,
            FieldType = placeholder.FieldType,
            FieldTypeDisplay = placeholder.FieldTypeDisplay,
            NullHandling = placeholder.NullHandling,
            ColumnName = placeholder.ColumnName,
        };
    }

    /// <summary>Whether <paramref name="goal"/> is <paramref name="from"/> or is reachable through references.</summary>
    private static bool Reaches(string from, string goal, Dictionary<string, ReferenceTarget> known)
    {
        var visited = new HashSet<string>();
        var pending = new Stack<string>();

        pending.Push(from);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            if (current == goal)
            {
                return true;
            }

            if (!visited.Add(current) || !known.TryGetValue(current, out var entity))
            {
                continue;
            }

            foreach (var next in entity.References)
            {
                pending.Push(next);
            }
        }

        return false;
    }

    private static void Report(
        List<PipelineDiagnostic> diagnostics,
        Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor,
        ReferenceMap reference,
        params string[] arguments
    ) =>
        diagnostics.Add(
            new PipelineDiagnostic(descriptor, reference.Call, EquatableArray.From(arguments))
        );
}
