using System.Globalization;
using System.Text;

namespace Torpor.Generators.Mapping.Documents;

/// <summary>
/// Supported <c>System.Text.Json.Serialization.JsonKnownNamingPolicy</c> constants (0..5).
/// .NET 11 added <c>PascalCase = 6</c>, which is rejected via <c>TORP0213</c> because its naming
/// algorithm is not emulated statically here.
/// </summary>
internal enum JsonKnownNamingPolicyKind
{
    Unspecified = 0,
    CamelCase = 1,
    SnakeCaseLower = 2,
    SnakeCaseUpper = 3,
    KebabCaseLower = 4,
    KebabCaseUpper = 5,
}

/// <summary>
/// Pure <c>netstandard2.0</c> replicas of <c>System.Text.Json.JsonNamingPolicy</c> transforms
/// (ADR-0037, Decision 1).
/// </summary>
internal static class JsonNamingPolicyTransform
{
    /// <summary>Validates that <paramref name="value"/> is a supported naming policy (0..5).</summary>
    public static bool TryFromInt(int value, out JsonKnownNamingPolicyKind policy)
    {
        if (value is >= 0 and <= 5)
        {
            policy = (JsonKnownNamingPolicyKind)value;
            return true;
        }

        policy = JsonKnownNamingPolicyKind.Unspecified;
        return false;
    }

    /// <summary>Applies <paramref name="policy"/> to CLR member <paramref name="name"/>.</summary>
    public static string Apply(string name, JsonKnownNamingPolicyKind policy) =>
        policy switch
        {
            JsonKnownNamingPolicyKind.Unspecified => name,
            JsonKnownNamingPolicyKind.CamelCase => ConvertCamelCase(name),
            JsonKnownNamingPolicyKind.SnakeCaseLower => ConvertSeparator(name, '_', upper: false),
            JsonKnownNamingPolicyKind.SnakeCaseUpper => ConvertSeparator(name, '_', upper: true),
            JsonKnownNamingPolicyKind.KebabCaseLower => ConvertSeparator(name, '-', upper: false),
            JsonKnownNamingPolicyKind.KebabCaseUpper => ConvertSeparator(name, '-', upper: true),
            _ => name,
        };

    private static string ConvertCamelCase(string name)
    {
        if (string.IsNullOrEmpty(name) || !char.IsUpper(name[0]))
        {
            return name;
        }

        var chars = name.ToCharArray();

        for (var i = 0; i < chars.Length; i++)
        {
            if (i == 1 && !char.IsUpper(chars[i]))
            {
                break;
            }

            var hasNext = i + 1 < chars.Length;

            if (i > 0 && hasNext && !char.IsUpper(chars[i + 1]))
            {
                if (chars[i + 1] == ' ')
                {
                    chars[i] = char.ToLowerInvariant(chars[i]);
                }

                break;
            }

            chars[i] = char.ToLowerInvariant(chars[i]);
        }

        return new string(chars);
    }

    private static string ConvertSeparator(string name, char separator, bool upper)
    {
        if (string.IsNullOrEmpty(name))
        {
            return name;
        }

        var builder = new StringBuilder(name.Length + 4);
        var state = SeparatorState.NotStarted;

        for (var i = 0; i < name.Length; i++)
        {
            var current = name[i];
            var category = CharUnicodeInfo.GetUnicodeCategory(current);

            switch (category)
            {
                case UnicodeCategory.UppercaseLetter:
                case UnicodeCategory.TitlecaseLetter:
                    if (
                        state
                            is SeparatorState.LowercaseLetterOrDigit
                                or SeparatorState.SpaceSeparator
                        || (
                            state == SeparatorState.UppercaseLetter
                            && i + 1 < name.Length
                            && CharUnicodeInfo.GetUnicodeCategory(name[i + 1])
                                == UnicodeCategory.LowercaseLetter
                        )
                    )
                    {
                        builder.Append(separator);
                    }

                    builder.Append(
                        upper ? char.ToUpperInvariant(current) : char.ToLowerInvariant(current)
                    );
                    state = SeparatorState.UppercaseLetter;
                    break;

                case UnicodeCategory.LowercaseLetter:
                case UnicodeCategory.DecimalDigitNumber:
                    if (state == SeparatorState.SpaceSeparator)
                    {
                        builder.Append(separator);
                    }

                    builder.Append(
                        upper ? char.ToUpperInvariant(current) : char.ToLowerInvariant(current)
                    );
                    state = SeparatorState.LowercaseLetterOrDigit;
                    break;

                case UnicodeCategory.SpaceSeparator:
                    if (state != SeparatorState.NotStarted)
                    {
                        state = SeparatorState.SpaceSeparator;
                    }

                    break;

                default:
                    builder.Append(current);
                    state = SeparatorState.NotStarted;
                    break;
            }
        }

        return builder.ToString();
    }

    private enum SeparatorState
    {
        NotStarted,
        UppercaseLetter,
        LowercaseLetterOrDigit,
        SpaceSeparator,
    }
}
