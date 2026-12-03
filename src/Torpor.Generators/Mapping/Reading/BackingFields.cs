using System;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>The compiler's naming convention for auto-property backing fields.</summary>
internal static class BackingFields
{
    private const string Prefix = "<";

    private const string Suffix = ">k__BackingField";

    /// <summary><c>Version</c> → <c>&lt;Version&gt;k__BackingField</c>.</summary>
    public static string BackingField(string propertyName) => Prefix + propertyName + Suffix;

    /// <summary><c>&lt;Version&gt;k__BackingField</c> → <c>Version</c>; null for any other name.</summary>
    public static string? PropertyOf(string fieldName)
    {
        var isBackingField =
            fieldName.Length > Prefix.Length + Suffix.Length
            && fieldName.StartsWith(Prefix, StringComparison.Ordinal)
            && fieldName.EndsWith(Suffix, StringComparison.Ordinal);

        return isBackingField
            ? fieldName.Substring(Prefix.Length, fieldName.Length - Prefix.Length - Suffix.Length)
            : null;
    }
}
