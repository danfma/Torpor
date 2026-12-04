using System;

namespace Torpor.Sql.Syntax;

/// <summary>The rules every list of a node follows: copied at construction, no null element, no column targeted twice.</summary>
internal static class SyntaxList
{
    /// <summary>Copies a list that must not be empty and must not hold a null element.</summary>
    public static T[] CopyNonEmpty<T>(ReadOnlySpan<T> items, string parameterName)
        where T : class
    {
        if (items.IsEmpty)
        {
            throw new ArgumentException("The list must not be empty.", parameterName);
        }

        return Copy(items, parameterName);
    }

    /// <summary>Throws when two items target the same column, by ordinal name comparison.</summary>
    public static void ThrowIfColumnRepeated<T>(
        T[] items,
        Func<T, ColumnReference> columnOf,
        string parameterName
    )
    {
        for (var i = 1; i < items.Length; i++)
        {
            var name = columnOf(items[i]).Name;

            for (var j = 0; j < i; j++)
            {
                if (string.Equals(columnOf(items[j]).Name, name, StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        $"Column '{name}' is a target more than once.",
                        parameterName
                    );
                }
            }
        }
    }

    /// <summary>Copies a list that must not hold a null element.</summary>
    public static T[] Copy<T>(ReadOnlySpan<T> items, string parameterName)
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

        return items.ToArray();
    }
}
