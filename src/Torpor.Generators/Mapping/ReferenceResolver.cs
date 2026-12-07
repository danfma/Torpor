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
/// diagnostic of the reader. A target the reader rejected is mapped, so it is not reported as
/// missing: the build fails on its own diagnostic, and the referencing mapping is rejected quietly.
/// </summary>
internal static class ReferenceResolver
{
    /// <summary>Resolves the references of a mapping; a mapping without references is returned as it is.</summary>
    /// <param name="result">What the reader made of the mapping.</param>
    /// <param name="entities">Every mapped entity of the compilation, as other mappings may reference it.</param>
    /// <returns>The mapping with its references completed, or no map and the diagnostics.</returns>
    public static MappingResult Resolve(MappingResult result, MappedEntities entities)
    {
        if (result.Map is not { } map || !(map.HasReferences || map.HasCollections))
        {
            return result;
        }

        var diagnostics = new List<PipelineDiagnostic>();
        var known = new Dictionary<string, ReferenceTarget>();

        foreach (var target in entities.Targets)
        {
            // An entity mapped twice is TORP0023's; the first mapping stands for it here.
            if (!known.ContainsKey(target.Identity))
            {
                known.Add(target.Identity, target);
            }
        }

        var rejected = new HashSet<string>(entities.Rejected);

        var members = map
            .Members.Select(member =>
                member.IsReference ? Resolved(member, map, known, rejected, diagnostics) : member
            )
            .ToList();

        var collections = map
            .Collections.Select(collection =>
                ResolvedCollection(collection, map, known, rejected, diagnostics)
            )
            .ToList();

        var all = EquatableArray.From(result.Diagnostics.Concat(diagnostics));

        return members.Contains(null) || collections.Contains(null)
            ? new MappingResult(null, all, result.EntityIdentity)
            : new MappingResult(
                map with
                {
                    Members = EquatableArray.From(members.OfType<MemberMap>()),
                    Collections = EquatableArray.From(collections.OfType<CollectionMap>()),
                },
                all,
                result.EntityIdentity
            );
    }

    /// <summary>The member completed, or <see langword="null"/> when its reference rejects the mapping.</summary>
    private static MemberMap? Resolved(
        MemberMap member,
        EntityMap map,
        Dictionary<string, ReferenceTarget> known,
        HashSet<string> rejected,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var reference = member.Reference!;

        if (!known.TryGetValue(reference.TargetIdentity, out var target))
        {
            if (rejected.Contains(reference.TargetIdentity))
            {
                return null;
            }

            Report(
                diagnostics,
                MappingDiagnostics.ReferenceTargetNotMapped,
                reference,
                member.FieldName,
                reference.TargetDisplay
            );

            return null;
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

            return null;
        }

        if (map.Tenant is null && target.IsTenantScoped)
        {
            Report(
                diagnostics,
                MappingDiagnostics.GlobalToTenantAssociation,
                reference,
                map.EntityDisplayName,
                target.Display
            );

            return null;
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

            return null;
        }

        return member with
        {
            Columns = EquatableArray.From([KeyColumn(member, target)]),
            Reference = reference with
            {
                TargetId = target.IdAccessor,
                TargetTenant = target.Tenant,
            },
        };
    }

    /// <summary>
    /// The collection completed with its child's foreign key column and back-reference field type
    /// (ADR-0009, Decision 8), or <see langword="null"/> when the child is not mapped (TORP0033) or
    /// its <c>Inverse</c> is not a <c>ManyToOne</c> back to this entity (TORP0035). A child the reader
    /// rejected is mapped, so it is not reported as missing: the build fails on its own diagnostic.
    /// </summary>
    private static CollectionMap? ResolvedCollection(
        CollectionMap collection,
        EntityMap map,
        Dictionary<string, ReferenceTarget> known,
        HashSet<string> rejected,
        List<PipelineDiagnostic> diagnostics
    )
    {
        if (!known.TryGetValue(collection.ChildIdentity, out var child))
        {
            if (!rejected.Contains(collection.ChildIdentity))
            {
                diagnostics.Add(
                    new PipelineDiagnostic(
                        MappingDiagnostics.CollectionChildNotMapped,
                        collection.Call,
                        EquatableArray.From([collection.FieldName, collection.ChildDisplay])
                    )
                );
            }

            return null;
        }

        var inverse = child.BackReferences.FirstOrDefault(back =>
            back.FieldName == collection.InverseField && back.TargetIdentity == map.EntityIdentity
        );

        if (map.Tenant is null && child.IsTenantScoped)
        {
            diagnostics.Add(
                new PipelineDiagnostic(
                    MappingDiagnostics.GlobalToTenantAssociation,
                    collection.Call,
                    EquatableArray.From([map.EntityDisplayName, child.Display])
                )
            );

            return null;
        }

        if (inverse is null)
        {
            diagnostics.Add(
                new PipelineDiagnostic(
                    MappingDiagnostics.CollectionInverseNotAReference,
                    collection.Call,
                    EquatableArray.From([
                        collection.FieldName,
                        collection.InverseField,
                        collection.ChildDisplay,
                        map.EntityDisplayName,
                    ])
                )
            );

            return null;
        }

        return collection with
        {
            InverseColumn = inverse.ColumnName,
            BackReferenceType = inverse.LazyRefType,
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
