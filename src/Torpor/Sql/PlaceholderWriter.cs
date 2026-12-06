using System;
using System.Globalization;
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

    /// <summary>
    /// The longest placeholder of any style, in characters: <c>@p</c> and the ten digits of
    /// <see cref="MaxIndex"/>.
    /// </summary>
    public const int MaxLength = 12;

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

    /// <summary>
    /// Writes the placeholder of the parameter at <paramref name="index"/> (zero-based) at the start
    /// of <paramref name="destination"/>, which holds at least <see cref="MaxLength"/> characters.
    /// </summary>
    /// <returns>The number of characters written.</returns>
    public static int WritePlaceholder(
        this PlaceholderStyle style,
        Span<char> destination,
        int index
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, MaxIndex);

        var (prefix, number) = style switch
        {
            PlaceholderStyle.Positional => ("$", index + 1),
            PlaceholderStyle.Named => ("@p", index),
            _ => throw new ArgumentOutOfRangeException(
                nameof(style),
                style,
                "Unknown placeholder style."
            ),
        };

        prefix.CopyTo(destination);
        number.TryFormat(
            destination[prefix.Length..],
            out var digits,
            provider: CultureInfo.InvariantCulture
        );

        return prefix.Length + digits;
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
