using System;
using System.Text;

namespace Torpor.Sql;

internal static class PlaceholderStyleRendering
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
