using System.Text;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>Default column names derived from member names; one place to change the convention.</summary>
internal static class ColumnNaming
{
    /// <summary>
    /// <c>PlacedAt</c> → <c>placed_at</c>. A run of capitals is one word (<c>CustomerID</c> →
    /// <c>customer_id</c>, <c>HTTPServer</c> → <c>http_server</c>), and so is a run of capitals
    /// with a plural <c>s</c> (<c>UserIDs</c> → <c>user_ids</c>) or with one lower-case letter
    /// before digits (<c>IPv4</c> → <c>ipv4</c>). Digits stay attached to the word before them
    /// (<c>Version2</c> → <c>version2</c>). A single capital before a word is a word of its own
    /// (<c>OAuth</c> → <c>o_auth</c>).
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

    /// <summary>
    /// A capital starts a word after a lower-case letter or a digit, or when it is the last capital
    /// of a run followed by a lower-case word (the <c>S</c> of <c>HTTPServer</c>).
    /// </summary>
    private static bool StartsWord(string name, int index)
    {
        if (index == 0 || !char.IsUpper(name[index]))
        {
            return false;
        }

        var previous = name[index - 1];

        var endsAcronym =
            char.IsUpper(previous)
            && index + 1 < name.Length
            && char.IsLower(name[index + 1])
            && !IsAcronymSuffix(name, index + 1);

        return char.IsLower(previous) || char.IsDigit(previous) || endsAcronym;
    }

    /// <summary>
    /// Whether the lower-case letter at <paramref name="start"/> is alone and belongs to the
    /// acronym before it: a plural <c>s</c> (<c>IDs</c>) or a letter before digits (<c>IPv4</c>).
    /// </summary>
    private static bool IsAcronymSuffix(string name, int start)
    {
        var next = start + 1;
        var isAlone = next == name.Length || !char.IsLower(name[next]);
        var isPlural = name[start] == 's';
        var isBeforeDigits = next < name.Length && char.IsDigit(name[next]);

        return isAlone && (isPlural || isBeforeDigits);
    }
}
