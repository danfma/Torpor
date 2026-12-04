using System;

namespace Torpor.Sql.Syntax;

/// <summary>The copy rules every list of a node follows: copied at construction, no null element.</summary>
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
