using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The rules every list of a node follows: no null element, no column targeted twice, and a copy
/// taken once the list is valid.
/// </summary>
internal static class SyntaxList
{
    /// <summary>Throws when a list is empty or holds a null element.</summary>
    public static void ThrowIfEmptyOrHoldsNull<T>(ReadOnlySpan<T> items, string parameterName)
        where T : class
    {
        if (items.IsEmpty)
        {
            throw new ArgumentException("The list must not be empty.", parameterName);
        }

        ThrowIfHoldsNull(items, parameterName);
    }

    /// <summary>Throws when a list holds a null element.</summary>
    public static void ThrowIfHoldsNull<T>(ReadOnlySpan<T> items, string parameterName)
        where T : class
    {
        foreach (var item in items)
        {
            if (item is null)
            {
                throw new ArgumentException(
                    "The list must not hold a null element.",
                    parameterName
                );
            }
        }
    }

    /// <summary>Throws when two items target the same column, by ordinal name comparison.</summary>
    /// <remarks>
    /// A set keeps it linear: entities can have tens of columns, and quoted identifiers are
    /// case-sensitive, so the comparison is ordinal.
    /// </remarks>
    public static void ThrowIfColumnRepeated<T>(
        ReadOnlySpan<T> items,
        Func<T, ColumnReference> columnOf,
        string parameterName
    )
    {
        var names = new HashSet<string>(items.Length, StringComparer.Ordinal);

        foreach (var item in items)
        {
            var name = columnOf(item).Name;

            if (!names.Add(name))
            {
                throw new ArgumentException(
                    $"Column '{name}' is a target more than once.",
                    parameterName
                );
            }
        }
    }
}
