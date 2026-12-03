using System;
using System.Text;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>Default names derived from fields; one place to change the convention.</summary>
internal static class ColumnNaming
{
    private const string BackingFieldPrefix = "<";

    private const string BackingFieldSuffix = ">k__BackingField";

    /// <summary>
    /// <c>_placedAt</c> → <c>PlacedAt</c>; an auto-property backing field
    /// (<c>&lt;Version&gt;k__BackingField</c>) gives its property name (<c>Version</c>).
    /// </summary>
    public static string MemberName(string fieldName)
    {
        if (PropertyOf(fieldName) is { } property)
        {
            return property;
        }

        var trimmed = fieldName.TrimStart('_');

        return trimmed.Length == 0
            ? fieldName
            : char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }

    /// <summary>
    /// <c>PlacedAt</c> → <c>placed_at</c>. A run of capitals is one word (<c>CustomerID</c> →
    /// <c>customer_id</c>, <c>HTTPServer</c> → <c>http_server</c>), and digits stay attached to the
    /// word before them (<c>Version2</c> → <c>version2</c>).
    /// </summary>
    public static string ColumnName(string memberName)
    {
        var builder = new StringBuilder(memberName.Length + 4);

        for (var index = 0; index < memberName.Length; index++)
        {
            var character = memberName[index];

            if (StartsWord(memberName, index))
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    public static string BackingField(string propertyName) =>
        BackingFieldPrefix + propertyName + BackingFieldSuffix;

    /// <summary><c>&lt;Version&gt;k__BackingField</c> → <c>Version</c>; null for any other name.</summary>
    public static string? PropertyOf(string fieldName)
    {
        var isBackingField =
            fieldName.Length > BackingFieldPrefix.Length + BackingFieldSuffix.Length
            && fieldName.StartsWith(BackingFieldPrefix, StringComparison.Ordinal)
            && fieldName.EndsWith(BackingFieldSuffix, StringComparison.Ordinal);

        return isBackingField
            ? fieldName.Substring(
                BackingFieldPrefix.Length,
                fieldName.Length - BackingFieldPrefix.Length - BackingFieldSuffix.Length
            )
            : null;
    }

    /// <summary>
    /// A capital starts a word after a lower-case letter or a digit, or when it is the last capital
    /// of a run followed by a lower-case letter (the <c>S</c> of <c>HTTPServer</c>).
    /// </summary>
    private static bool StartsWord(string name, int index)
    {
        if (index == 0 || !char.IsUpper(name[index]))
        {
            return false;
        }

        var previous = name[index - 1];

        var endsAcronym =
            char.IsUpper(previous) && index + 1 < name.Length && char.IsLower(name[index + 1]);

        return char.IsLower(previous) || char.IsDigit(previous) || endsAcronym;
    }
}
