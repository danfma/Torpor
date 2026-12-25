using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>The columns of a join table as arrays, one array a column (ADR-0035, Slice 5).</summary>
internal sealed partial class JoinTable
{
    /// <summary>
    /// Gets the columns a statement that writes many links takes from arrays, or
    /// <see langword="null"/> when a column is not described or its provider type has no array form
    /// Torpor sends, so the table keeps one command per link.
    /// </summary>
    internal JoinArrayShape? ArrayShape()
    {
        if (
            _pairDefinitions is null
            || !Array.TrueForAll(_pairDefinitions, static d => SendsAsArray(d.ProviderType))
        )
        {
            return null;
        }

        var columns = PairColumns();
        var names = new string[_pairDefinitions.Length];
        var casts = new DatabaseTypeName?[_pairDefinitions.Length];

        for (var i = 0; i < names.Length; i++)
        {
            names[i] = columns[i].Name;
            casts[i] = _pairDefinitions[i].DatabaseType;
        }

        return new JoinArrayShape(Table, names, casts, JoinTenantColumn);
    }

    // An allow list: each is an array Npgsql writes whatever its values. A date and time is left
    // out, because its array type depends on the values, and a byte because its array is bytea.
    internal static bool SendsAsArray(Type type) =>
        type == typeof(long)
        || type == typeof(int)
        || type == typeof(short)
        || type == typeof(Guid)
        || type == typeof(string)
        || type == typeof(decimal)
        || type == typeof(bool)
        || type == typeof(DateOnly);

    // The definitions of the pair columns, in the order of PairColumns without the tenant.
    private static ColumnDefinition[]? PairDefinitions(
        EntityShape ownerShape,
        EntityShape targetShape,
        ColumnDefinition[]? owner,
        ColumnDefinition[]? target,
        int[] sharedOwnerIndexForTarget
    )
    {
        if (owner is null || target is null)
        {
            return null;
        }

        var definitions = new List<ColumnDefinition>();

        foreach (var ordinal in ownerShape.KeyOrdinals)
        {
            definitions.Add(owner[ordinal]);
        }

        for (var i = 0; i < sharedOwnerIndexForTarget.Length; i++)
        {
            if (sharedOwnerIndexForTarget[i] < 0)
            {
                definitions.Add(target[targetShape.KeyOrdinals[i]]);
            }
        }

        return [.. definitions];
    }
}
