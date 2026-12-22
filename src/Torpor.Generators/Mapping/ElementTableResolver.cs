using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Validates cross-entity element collection table collisions (<c>TORP0192</c> and
/// <c>TORP0026</c>, ADR-0036) across every resolved mapping in the compilation. Purely value-equal
/// with zero Roslyn syntax or symbol dependencies.
/// </summary>
internal static class ElementTableResolver
{
    /// <summary>
    /// Rejects any mapping whose element collection table collides ordinally (<c>TORP0192</c>) or
    /// case-only (<c>TORP0026</c>) with another entity's table or another entity's element
    /// collection table. Must run before <see cref="HierarchyResolver.PropagateRejections"/> so
    /// rejections on a TPH root propagate to its subclasses.
    /// </summary>
    public static EquatableArray<MappingResult> Validate(EquatableArray<MappingResult> results)
    {
        var (entityTables, allBags) = CollectTables(results);

        if (allBags.Count == 0)
        {
            return results;
        }

        var extra = new Dictionary<int, List<PipelineDiagnostic>>();

        for (var i = 0; i < allBags.Count; i++)
        {
            CheckAgainstEntityTables(allBags[i], entityTables, extra);
            CheckAgainstOtherBags(allBags, i, extra);
        }

        return extra.Count == 0 ? results : ApplyRejections(results, extra);
    }

    private static (List<EntityTableEntry> EntityTables, List<BagTableEntry> AllBags) CollectTables(
        EquatableArray<MappingResult> results
    )
    {
        var entityTables = new List<EntityTableEntry>();
        var allBags = new List<BagTableEntry>();

        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Subclass is { } subclass)
            {
                foreach (var bag in subclass.ElementCollections)
                {
                    allBags.Add(new BagTableEntry(i, bag, subclass.EntityIdentity));
                }
            }

            if (results[i].Map is not { } map)
            {
                continue;
            }

            entityTables.Add(
                new EntityTableEntry(
                    map.Table.Schema ?? "",
                    map.Table.Name,
                    map.Table.Display,
                    map.EntityIdentity
                )
            );

            foreach (var bag in map.ElementCollections)
            {
                allBags.Add(new BagTableEntry(i, bag, map.EntityIdentity));
            }
        }

        return (entityTables, allBags);
    }

    private static void CheckAgainstEntityTables(
        BagTableEntry entry,
        List<EntityTableEntry> entityTables,
        Dictionary<int, List<PipelineDiagnostic>> extra
    )
    {
        var (schema, name) = entry.Bag.TableKey;

        foreach (var table in entityTables)
        {
            if (table.OwnerId == entry.OwnerId)
            {
                continue;
            }

            if (TablesEqual(schema, name, table.Schema, table.Name, StringComparison.Ordinal))
            {
                AddDiagnostic(
                    extra,
                    entry.ResultIndex,
                    MappingDiagnostics.ElementBagTableCollision,
                    entry.Bag,
                    entry.Bag.Table.Display,
                    entry.Bag.FieldName,
                    $"entity table '{table.Display}'"
                );
            }
            else if (
                TablesEqual(
                    schema,
                    name,
                    table.Schema,
                    table.Name,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                AddDiagnostic(
                    extra,
                    entry.ResultIndex,
                    MappingDiagnostics.ColumnsDifferOnlyInCase,
                    entry.Bag,
                    $"'{table.Display}', '{entry.Bag.Table.Display}'"
                );
            }
        }
    }

    private static void CheckAgainstOtherBags(
        List<BagTableEntry> allBags,
        int index,
        Dictionary<int, List<PipelineDiagnostic>> extra
    )
    {
        var entry = allBags[index];
        var (schema, name) = entry.Bag.TableKey;

        for (var j = index + 1; j < allBags.Count; j++)
        {
            var other = allBags[j];

            if (other.OwnerId == entry.OwnerId)
            {
                continue;
            }

            var (otherSchema, otherName) = other.Bag.TableKey;

            if (TablesEqual(schema, name, otherSchema, otherName, StringComparison.Ordinal))
            {
                AddDiagnostic(
                    extra,
                    entry.ResultIndex,
                    MappingDiagnostics.ElementBagTableCollision,
                    entry.Bag,
                    entry.Bag.Table.Display,
                    entry.Bag.FieldName,
                    $"element collection '{other.Bag.FieldName}'"
                );

                AddDiagnostic(
                    extra,
                    other.ResultIndex,
                    MappingDiagnostics.ElementBagTableCollision,
                    other.Bag,
                    other.Bag.Table.Display,
                    other.Bag.FieldName,
                    $"element collection '{entry.Bag.FieldName}'"
                );
            }
            else if (
                TablesEqual(
                    schema,
                    name,
                    otherSchema,
                    otherName,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                var pair = $"'{entry.Bag.Table.Display}', '{other.Bag.Table.Display}'";

                AddDiagnostic(
                    extra,
                    entry.ResultIndex,
                    MappingDiagnostics.ColumnsDifferOnlyInCase,
                    entry.Bag,
                    pair
                );

                AddDiagnostic(
                    extra,
                    other.ResultIndex,
                    MappingDiagnostics.ColumnsDifferOnlyInCase,
                    other.Bag,
                    pair
                );
            }
        }
    }

    private static EquatableArray<MappingResult> ApplyRejections(
        EquatableArray<MappingResult> results,
        Dictionary<int, List<PipelineDiagnostic>> extra
    )
    {
        var updated = new MappingResult[results.Count];

        for (var i = 0; i < results.Count; i++)
        {
            var result = results[i];

            updated[i] = extra.TryGetValue(i, out var diagnostics)
                ? result with
                {
                    Map = null,
                    Subclass = null,
                    Diagnostics = EquatableArray.From(result.Diagnostics.Concat(diagnostics)),
                }
                : result;
        }

        return EquatableArray.From(updated);
    }

    private static bool TablesEqual(
        string schemaA,
        string nameA,
        string schemaB,
        string nameB,
        StringComparison comparison
    ) => string.Equals(schemaA, schemaB, comparison) && string.Equals(nameA, nameB, comparison);

    private static void AddDiagnostic(
        Dictionary<int, List<PipelineDiagnostic>> extra,
        int resultIndex,
        DiagnosticDescriptor descriptor,
        ElementBagMap bag,
        params string[] args
    )
    {
        if (!extra.TryGetValue(resultIndex, out var list))
        {
            list = [];
            extra[resultIndex] = list;
        }

        list.Add(PipelineDiagnostic.OfSpan(descriptor, bag.Call, EquatableArray.From(args)));
    }

    private readonly record struct EntityTableEntry(
        string Schema,
        string Name,
        string Display,
        string OwnerId
    );

    private readonly record struct BagTableEntry(
        int ResultIndex,
        ElementBagMap Bag,
        string OwnerId
    );
}
