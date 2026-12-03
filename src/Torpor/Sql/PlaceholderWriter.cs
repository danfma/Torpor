using System;
using System.Text;

namespace Torpor.Sql;

/// <summary>Writes parameter placeholders in the style of a driver.</summary>
internal static class PlaceholderWriter
{
    /// <summary>Appends the placeholder of the parameter at <paramref name="index"/> (zero-based).</summary>
    public static void AppendPlaceholder(
        this PlaceholderStyle style,
        StringBuilder builder,
        int index
    )
    {
        switch (style)
        {
            case PlaceholderStyle.Positional:
                builder.Append('$').Append(index + 1);

                break;
            case PlaceholderStyle.Named:
                builder.Append("@p").Append(index);

                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(style),
                    style,
                    "Unknown placeholder style."
                );
        }
    }
}
