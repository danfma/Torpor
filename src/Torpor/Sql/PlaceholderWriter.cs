using System;
using System.Text;

namespace Torpor.Sql;

/// <summary>Writes parameter placeholders in the style of a driver.</summary>
internal static class PlaceholderWriter
{
    /// <summary>
    /// The highest parameter index a placeholder can number: a positional placeholder writes
    /// <c>index + 1</c>, which must not overflow.
    /// </summary>
    public const int MaxIndex = int.MaxValue - 1;

    /// <summary>Throws when <paramref name="style"/> is not a defined placeholder style.</summary>
    public static void ThrowIfUndefined(PlaceholderStyle style, string parameterName)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                style,
                "Unknown placeholder style."
            );
        }
    }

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
