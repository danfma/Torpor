using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping;

/// <summary>
/// No owning join table takes the name of another table of the compilation, even one that differs
/// only in letter case: another owning join table, an entity's or an element collection's (TORP0176). Two
/// collections of one owner to one target through one table are one mapping twice (TORP0182).
/// </summary>
internal static class JoinTableNames
{
    public static void Check(ManyToManyResolution mappings)
    {
        var joins = OwningJoinsOf(mappings);
        var taken = OtherTablesOf(mappings);

        for (var i = 0; i < joins.Count; i++)
        {
            foreach (var (table, claimer) in taken)
            {
                Compare(mappings, joins[i].Index, joins[i].Collection, table, claimer);
            }

            for (var j = 0; j < joins.Count; j++)
            {
                if (i == j)
                {
                    continue;
                }

                if (!IsSameMapping(joins[i], joins[j]))
                {
                    CompareJoins(mappings, joins[i], joins[j]);
                }
                else if (i < j)
                {
                    ReportDuplicate(mappings, joins[i], joins[j].Collection);
                }
            }
        }
    }

    private static List<Join> OwningJoinsOf(ManyToManyResolution mappings) =>
        [
            .. mappings.Maps.SelectMany(entry =>
                entry
                    .Map.ManyToMany.Where(collection =>
                        !collection.IsInverse && collection.Table is not null
                    )
                    .Select(collection => new Join(entry.Index, entry.Map, collection))
            ),
        ];

    /// <summary>The tables of the entities and of their element collections, a subclass's included.</summary>
    private static List<(MappedTable Table, string Claimer)> OtherTablesOf(
        ManyToManyResolution mappings
    ) =>
        [
            .. mappings.Maps.SelectMany(entry =>
                entry
                    .Map.ElementCollections.Select(ClaimOf)
                    .Prepend((entry.Map.Table, $"the table of '{entry.Map.EntityDisplayName}'"))
            ),
            .. mappings.Subclasses.SelectMany(subclass =>
                subclass.ElementCollections.Select(ClaimOf)
            ),
        ];

    private static (MappedTable Table, string Claimer) ClaimOf(ElementBagMap bag) =>
        (bag.Table, $"element collection '{bag.FieldName}'");

    private static bool IsSameMapping(Join first, Join second) =>
        first.Index == second.Index
        && first.Collection.TargetIdentity == second.Collection.TargetIdentity
        && SameName(first.Collection.Table!, second.Collection.Table!, StringComparison.Ordinal);

    private static void CompareJoins(ManyToManyResolution mappings, Join join, Join other) =>
        Compare(
            mappings,
            join.Index,
            join.Collection,
            other.Collection.Table!,
            $"the join table of collection '{other.Collection.FieldName}' of '{other.Map.EntityDisplayName}'"
        );

    private static void ReportDuplicate(
        ManyToManyResolution mappings,
        Join first,
        ManyToManyMap second
    ) =>
        mappings.Report(
            first.Index,
            MappingDiagnostics.DuplicateManyToMany,
            first.Collection,
            ManyToManyResolution.Quoted([first.Collection, second]),
            first.Map.EntityDisplayName,
            $"map the same target through the join table '{first.Collection.Table!.Display}'"
        );

    private static void Compare(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection,
        MappedTable other,
        string claimer
    )
    {
        var table = collection.Table!;

        if (SameName(table, other, StringComparison.Ordinal))
        {
            mappings.Report(
                index,
                MappingDiagnostics.ManyToManyTableCollision,
                collection,
                table.Display,
                collection.FieldName,
                claimer
            );
        }
        else if (SameName(table, other, StringComparison.OrdinalIgnoreCase))
        {
            mappings.Report(
                index,
                MappingDiagnostics.ManyToManyTableCollision,
                collection,
                table.Display,
                collection.FieldName,
                $"'{other.Display}', {claimer}, which differs only in letter case"
            );
        }
    }

    private static bool SameName(
        MappedTable first,
        MappedTable second,
        StringComparison comparison
    ) =>
        string.Equals(first.Schema ?? "", second.Schema ?? "", comparison)
        && string.Equals(first.Name, second.Name, comparison);

    private readonly record struct Join(int Index, EntityMap Map, ManyToManyMap Collection);
}
