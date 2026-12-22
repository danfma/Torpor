using System.Globalization;
using System.Text;

namespace Torpor.Layout;

/// <summary>
/// The name of a constraint or an index that no mapping names (ADR-0040, Decision 5; ADR-0021,
/// Decision 9): deterministic, and within PostgreSQL's limit of 63 bytes for an identifier. Linked
/// into the runtime and the generator, so both give one name. The rule cannot change: later
/// migrations name these objects.
/// </summary>
internal static class DerivedIdentifier
{
    private const int Limit = 63;
    private const int HashLength = 8;

    /// <summary>
    /// <paramref name="stem"/> and <paramref name="suffix"/>; when that is longer than 63 UTF-8
    /// bytes, a prefix of the stem cut at a character boundary, <c>_</c>, eight hex digits of a
    /// stable hash of the whole stem, then the suffix.
    /// </summary>
    /// <param name="stem">The readable part: a table, or a table and its columns.</param>
    /// <param name="suffix">The kind of object, in ASCII, such as <c>_fkey</c>.</param>
    /// <returns>The name, unquoted.</returns>
    public static string For(string stem, string suffix)
    {
        var full = stem + suffix;

        if (Encoding.UTF8.GetByteCount(full) <= Limit)
        {
            return full;
        }

        var hash = StableHash.Of(stem).ToString("x" + HashLength, CultureInfo.InvariantCulture);
        var budget = Limit - suffix.Length - 1 - HashLength;

        return TruncatedTo(stem, budget) + "_" + hash + suffix;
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
