using System.Text;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>Default names derived from fields; one place to change the convention.</summary>
internal static class ColumnNaming
{
    /// <summary><c>_placedAt</c> → <c>PlacedAt</c>.</summary>
    public static string MemberName(string fieldName)
    {
        var trimmed = fieldName.TrimStart('_');

        return trimmed.Length == 0
            ? fieldName
            : char.ToUpperInvariant(trimmed[0]) + trimmed.Substring(1);
    }

    /// <summary><c>PlacedAt</c> → <c>placed_at</c>.</summary>
    public static string ColumnName(string memberName)
    {
        var builder = new StringBuilder(memberName.Length + 4);

        for (var index = 0; index < memberName.Length; index++)
        {
            var character = memberName[index];

            if (char.IsUpper(character) && index > 0)
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        return builder.ToString();
    }

    public static string BackingField(string propertyName) => $"<{propertyName}>k__BackingField";
}
