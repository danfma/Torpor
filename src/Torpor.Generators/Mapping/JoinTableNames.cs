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
    public static void Check(ManyToManyMappings mappings)
    {
        var joins = new List<(int Index, EntityMap Map, ManyToManyMap Collection)>();
        var taken = new List<(MappedTable Table, string Claimer)>();

        foreach (var (index, map) in mappings.Maps)
        {
            taken.Add((map.Table, $"the table of '{map.EntityDisplayName}'"));

            foreach (var bag in map.ElementCollections)
            {
                taken.Add((bag.Table, $"element collection '{bag.FieldName}'"));
            }

            foreach (var collection in map.ManyToMany)
            {
                if (!collection.IsInverse && collection.Table is not null)
                {
                    joins.Add((index, map, collection));
                }
            }
        }

        for (var i = 0; i < joins.Count; i++)
        {
            var (index, map, collection) = joins[i];
            var table = collection.Table!;

            foreach (var (other, claimer) in taken)
            {
                Compare(mappings, index, collection, other, claimer);
            }

            for (var j = 0; j < joins.Count; j++)
            {
                var other = joins[j];

                if (i == j)
                {
                    continue;
                }

                if (
                    other.Index == index
                    && other.Collection.TargetIdentity == collection.TargetIdentity
                    && SameName(table, other.Collection.Table!, StringComparison.Ordinal)
                )
                {
                    if (i < j)
                    {
                        mappings.Report(
                            index,
                            MappingDiagnostics.DuplicateManyToMany,
                            collection,
                            ManyToManyResolver.Quoted([collection, other.Collection]),
                            map.EntityDisplayName,
                            $"map the same target through the join table '{table.Display}'"
                        );
                    }

                    continue;
                }

                Compare(
                    mappings,
                    index,
                    collection,
                    other.Collection.Table!,
                    $"the join table of collection '{other.Collection.FieldName}' of '{other.Map.EntityDisplayName}'"
                );
            }
        }
    }

    private static void Compare(
        ManyToManyMappings mappings,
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
}
