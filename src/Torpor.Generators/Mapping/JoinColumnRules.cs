using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The column rules of an owning join table (ADR-0035): one column per key leaf (TORP0173), no
/// column used twice unless the two keys share it (TORP0174) with one type (TORP0175), and a tenant
/// column of its own for a tenant owner (TORP0181).
/// </summary>
internal static class JoinColumnRules
{
    /// <summary>The collection with its tenant column, or <see langword="null"/> when a rule was reported.</summary>
    public static ManyToManyMap? Resolve(
        ManyToManyResolution mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection,
        ReferenceTarget target
    )
    {
        var owner = map.Identity.Columns;

        // Both counts are checked, so one build names both mistakes.
        var counted =
            CountMatches(
                mappings,
                index,
                collection,
                "Key",
                collection.OwnerKey,
                owner,
                map.EntityDisplayName
            )
            & CountMatches(
                mappings,
                index,
                collection,
                "ManyToMany",
                collection.TargetKey,
                target.IdColumns,
                target.Display
            );

        if (!counted || !DistinctColumns(mappings, index, map, collection, target))
        {
            return null;
        }

        return WithTenant(mappings, index, map, collection);
    }

    private static bool CountMatches(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection,
        string modifier,
        EquatableArray<string> columns,
        EquatableArray<MappedColumn> leaves,
        string entity
    )
    {
        if (columns.Count == leaves.Count)
        {
            return true;
        }

        mappings.Report(
            index,
            MappingDiagnostics.ManyToManyKeyCount,
            collection,
            collection.FieldName,
            modifier,
            columns.Count.ToString(CultureInfo.InvariantCulture),
            entity,
            leaves.Count.ToString(CultureInfo.InvariantCulture)
        );

        return false;
    }

    private static bool DistinctColumns(
        ManyToManyResolution mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection,
        ReferenceTarget target
    ) =>
        NamedOncePerSide(mappings, index, collection)
        && SharedColumnsAgree(mappings, index, map, collection, target)
        && EachSideKeepsItsOwn(mappings, index, collection);

    private static bool NamedOncePerSide(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection
    )
    {
        var repeated = FirstRepeated(collection.OwnerKey) ?? FirstRepeated(collection.TargetKey);

        return repeated is null
            || RefuseColumn(
                mappings,
                index,
                collection,
                repeated,
                "one side names it twice, ignoring letter case"
            );
    }

    private static bool SharedColumnsAgree(
        ManyToManyResolution mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection,
        ReferenceTarget target
    )
    {
        for (var leaf = 0; leaf < collection.TargetKey.Count; leaf++)
        {
            var match = IndexIgnoringCase(collection.OwnerKey, collection.TargetKey[leaf]);

            if (match >= 0 && !Agrees(mappings, index, map, collection, target, match, leaf))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A column of both keys is one column: written the same way, never in a self-reference, of one type.</summary>
    private static bool Agrees(
        ManyToManyResolution mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection,
        ReferenceTarget target,
        int match,
        int leaf
    )
    {
        var column = collection.TargetKey[leaf];
        var other = collection.OwnerKey[match];

        if (other != column)
        {
            return RefuseColumn(
                mappings,
                index,
                collection,
                column,
                $"it differs from '{other}' only in letter case"
            );
        }

        if (collection.TargetIdentity == map.EntityIdentity)
        {
            return RefuseColumn(
                mappings,
                index,
                collection,
                column,
                "a self-referential collection needs distinct columns on both sides"
            );
        }

        return SameType(
            mappings,
            index,
            collection,
            column,
            map.Identity.Columns[match],
            target.IdColumns[leaf]
        );
    }

    private static bool SameType(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection,
        string column,
        MappedColumn ownerLeaf,
        MappedColumn targetLeaf
    )
    {
        var ownerType = TypeOf(ownerLeaf);
        var targetType = TypeOf(targetLeaf);

        if (ownerType == targetType)
        {
            return true;
        }

        mappings.Report(
            index,
            MappingDiagnostics.ManyToManySharedColumnType,
            collection,
            collection.FieldName,
            column,
            ownerType,
            targetType
        );

        return false;
    }

    private static bool EachSideKeepsItsOwn(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection
    )
    {
        var shared = collection.TargetKey.Count(column =>
            IndexIgnoringCase(collection.OwnerKey, column) >= 0
        );

        return shared == 0
            || (shared < collection.OwnerKey.Count && shared < collection.TargetKey.Count)
            || RefuseColumn(
                mappings,
                index,
                collection,
                collection.OwnerKey[0],
                "each side needs at least one column the other does not use"
            );
    }

    private static bool RefuseColumn(
        ManyToManyResolution mappings,
        int index,
        ManyToManyMap collection,
        string column,
        string reason
    )
    {
        mappings.Report(
            index,
            MappingDiagnostics.DuplicateManyToManyColumn,
            collection,
            collection.FieldName,
            column,
            reason
        );

        return false;
    }

    private static ManyToManyMap? WithTenant(
        ManyToManyResolution mappings,
        int index,
        EntityMap map,
        ManyToManyMap collection
    )
    {
        ManyToManyMap? Refuse(string reason)
        {
            mappings.Report(
                index,
                MappingDiagnostics.InvalidManyToManyColumn,
                collection,
                collection.FieldName,
                reason
            );

            return null;
        }

        if (map.Tenant is not { } tenant)
        {
            // A global owner with a tenant target was refused (TORP0180): both are global here.
            return collection.TenantColumn is null
                ? collection
                : Refuse("cannot declare .TenantColumn(...) when both entities are global");
        }

        var column = collection.TenantColumn ?? tenant.Columns[0].ColumnName;

        return
            IndexIgnoringCase(collection.OwnerKey, column) >= 0
            || IndexIgnoringCase(collection.TargetKey, column) >= 0
            ? Refuse($"cannot use '{column}' as both the tenant column and a key column")
            : collection with
            {
                TenantColumn = column,
            };
    }

    /// <summary>The provider type, with the database type a native enum names.</summary>
    private static string TypeOf(MappedColumn column)
    {
        var provider = column.ProviderType.TrimEnd('?');

        return column.Conversion?.DatabaseTypeExpression is { } database
            ? $"{provider} ({database})"
            : provider;
    }

    private static string? FirstRepeated(IEnumerable<string> columns) =>
        columns
            .GroupBy(column => column, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(group => group.Count() > 1)
            ?.Key;

    private static int IndexIgnoringCase(EquatableArray<string> columns, string column)
    {
        for (var index = 0; index < columns.Count; index++)
        {
            if (string.Equals(columns[index], column, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }
}
