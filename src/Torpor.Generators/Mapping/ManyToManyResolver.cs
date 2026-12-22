using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Completes and checks the many-to-many collections of the compilation (ADR-0035) with what only
/// the other mappings know: targets, key leaves, tenancy, join table names, and the owning side an
/// inverse takes its table from. A mapping with a diagnostic here is rejected. A collection whose
/// counterpart was rejected rejects its mapping quietly: the build fails on the counterpart's own
/// diagnostic. Value-equal, with no Roslyn syntax or symbol dependencies.
/// </summary>
internal static class ManyToManyResolver
{
    public static EquatableArray<MappingResult> Validate(
        EquatableArray<MappingResult> results,
        MappedEntities entities
    )
    {
        if (!results.Any(result => result.Map is { ManyToMany.Count: > 0 }))
        {
            return results;
        }

        var mappings = new ManyToManyMappings(results, entities);

        // Owning sides first: an inverse takes its columns from a side that was accepted.
        ResolveSides(mappings, inverse: false);
        JoinTableNames.Check(mappings);
        ResolveSides(mappings, inverse: true);
        ReportSharedOwningFields(mappings);

        return mappings.Resolved();
    }

    private static void ResolveSides(ManyToManyMappings mappings, bool inverse)
    {
        foreach (var (index, map) in mappings.Maps)
        {
            foreach (var collection in map.ManyToMany.Where(c => c.IsInverse == inverse))
            {
                if (!mappings.Targets.TryGetValue(collection.TargetIdentity, out var target))
                {
                    ReportUnmapped(mappings, index, collection);
                }
                else if (map.Tenant is null && target.IsTenantScoped)
                {
                    mappings.Report(
                        index,
                        MappingDiagnostics.GlobalToTenantManyToMany,
                        collection,
                        map.EntityDisplayName,
                        target.Display
                    );
                }
                else if (inverse)
                {
                    ResolveInverse(mappings, index, map, collection);
                }
                else if (
                    JoinColumnRules.Resolve(mappings, index, map, collection, target) is
                    { } resolved
                )
                {
                    mappings.Replace(index, resolved);
                }
            }
        }
    }

    private static void ReportUnmapped(
        ManyToManyMappings mappings,
        int index,
        ManyToManyMap collection
    )
    {
        if (mappings.IsRejectedByReader(collection.TargetIdentity))
        {
            mappings.Reject(index);

            return;
        }

        mappings.Report(
            index,
            MappingDiagnostics.ManyToManyTargetNotMapped,
            collection,
            collection.FieldName,
            collection.TargetDisplay
        );
    }

    private static void ResolveInverse(
        ManyToManyMappings mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection
    )
    {
        // A target that is mapped but has no accepted map failed on a diagnostic of its own.
        if (!mappings.TryFind(collection.TargetIdentity, out var targetIndex, out var target))
        {
            if (mappings.IsMappedWithoutMap(collection.TargetIdentity))
            {
                mappings.Reject(index);

                return;
            }
        }

        var owning = target?.ManyToMany.FirstOrDefault(other =>
            !other.IsInverse
            && other.FieldName == collection.InverseField
            && other.TargetIdentity == map.EntityIdentity
        );

        if (owning is null)
        {
            mappings.Report(
                index,
                MappingDiagnostics.ManyToManyInverseNotOwning,
                collection,
                collection.FieldName,
                collection.InverseField!,
                collection.TargetDisplay,
                map.EntityDisplayName
            );
        }
        else if (mappings.IsRejected(targetIndex))
        {
            mappings.Reject(index);
        }
        else
        {
            mappings.Replace(
                index,
                collection with
                {
                    Table = owning.Table,
                    OwnerKey = owning.TargetKey,
                    TargetKey = owning.OwnerKey,
                    TenantColumn = owning.TenantColumn,
                }
            );
        }
    }

    private static void ReportSharedOwningFields(ManyToManyMappings mappings)
    {
        foreach (var (index, map) in mappings.Maps)
        {
            var shared = map
                .ManyToMany.Where(collection => collection.IsInverse)
                .GroupBy(collection => (collection.TargetIdentity, collection.InverseField))
                .Where(group => group.Count() > 1);

            foreach (var group in shared)
            {
                var first = group.First();

                mappings.Report(
                    index,
                    MappingDiagnostics.DuplicateManyToMany,
                    first,
                    Quoted(group),
                    map.EntityDisplayName,
                    $"are both the inverse of '{first.InverseField}' of '{first.TargetDisplay}'"
                );
            }
        }
    }

    public static string Quoted(IEnumerable<ManyToManyMap> collections) =>
        string.Join(", ", collections.Select(collection => $"'{collection.FieldName}'"));
}
