using System.Globalization;
using System.Text;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// The name of the check constraint of an enum column (ADR-0021, Decision 9): deterministic, and
/// within PostgreSQL's limit of 63 bytes for an identifier.
/// </summary>
internal static class EnumConstraintName
{
    private const int Limit = 63;
    private const string Suffix = "_check";
    private const int HashLength = 8;

    /// <summary>
    /// <c>&lt;table&gt;_&lt;column&gt;_check</c>; when that is longer than 63 UTF-8 bytes, a prefix of
    /// <c>&lt;table&gt;_&lt;column&gt;</c>, <c>_</c>, eight hex digits of a stable hash of the whole, then <c>_check</c>.
    /// </summary>
    public static string For(string table, string column)
    {
        var stem = table + "_" + column;
        var full = stem + Suffix;

        if (Encoding.UTF8.GetByteCount(full) <= Limit)
        {
            return full;
        }

        var hash = StableHash.Of(stem).ToString("x" + HashLength, CultureInfo.InvariantCulture);
        var budget = Limit - Suffix.Length - 1 - HashLength;

        return TruncatedTo(stem, budget) + "_" + hash + Suffix;
    }

    private static string TruncatedTo(string text, int bytes)
    {
        var result = new StringBuilder();
        var used = 0;

        for (var index = 0; index < text.Length; index++)
        {
            var length = char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
            var piece = text.Substring(index, length);
            var size = Encoding.UTF8.GetByteCount(piece);

            if (used + size > bytes)
            {
                break;
            }

            result.Append(piece);
            used += size;
            index += length - 1;
        }

        return result.ToString();
    }
}
