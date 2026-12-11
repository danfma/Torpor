using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// Computes the stored name of an enum member from its C# name by a naming policy (ADR-0021,
/// Decision 1b). Everything here runs in the generator: the generated code holds the results as literals.
/// </summary>
internal static class EnumNamePolicy
{
    /// <summary>Whether <paramref name="value"/> is a policy this generator knows.</summary>
    public static bool IsKnown(int value) => Enum.IsDefined(typeof(NamingPolicy), value);

    /// <summary>
    /// The stored name of a member, or an empty string when the policy leaves no word (a name of
    /// only underscores).
    /// </summary>
    public static string Apply(NamingPolicy policy, string member)
    {
        var words = Words(member);

        return policy switch
        {
            NamingPolicy.AsDeclared => member,
            NamingPolicy.PascalCase => string.Concat(words.Select(Capitalized)),
            NamingPolicy.SnakeCase => string.Join("_", words.Select(Lower)),
            NamingPolicy.KebabCase => string.Join("-", words.Select(Lower)),
            NamingPolicy.UpperSnakeCase => string.Join("_", words.Select(Upper)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(policy),
                policy,
                "Not a naming policy."
            ),
        };
    }

    /// <summary>
    /// The words of a member name: an underscore ends a word; a word ends before an upper-case letter
    /// that follows a lower-case letter or a digit; inside a run of upper-case letters it ends before
    /// the last one when a lower-case letter follows it. A digit stays with the word before it.
    /// </summary>
    public static IReadOnlyList<string> Words(string name)
    {
        var words = new List<string>();
        var word = new StringBuilder();

        for (var index = 0; index < name.Length; index++)
        {
            var current = name[index];

            if (current == '_')
            {
                Flush(words, word);

                continue;
            }

            if (word.Length > 0 && StartsNewWord(name, index))
            {
                Flush(words, word);
            }

            word.Append(current);
        }

        Flush(words, word);

        return words;
    }

    private static bool StartsNewWord(string name, int index)
    {
        var current = name[index];

        if (!char.IsUpper(current))
        {
            return false;
        }

        var previous = name[index - 1];

        if (char.IsLower(previous) || char.IsDigit(previous))
        {
            return true;
        }

        // Inside a run of upper-case letters, the last one begins a word when a lower-case letter follows.
        return char.IsUpper(previous) && index + 1 < name.Length && char.IsLower(name[index + 1]);
    }

    private static void Flush(List<string> words, StringBuilder word)
    {
        if (word.Length == 0)
        {
            return;
        }

        words.Add(word.ToString());
        word.Clear();
    }

    private static string Lower(string word) => word.ToLower(CultureInfo.InvariantCulture);

    private static string Upper(string word) => word.ToUpper(CultureInfo.InvariantCulture);

    private static string Capitalized(string word) =>
        word.Substring(0, 1).ToUpper(CultureInfo.InvariantCulture)
        + word.Substring(1).ToLower(CultureInfo.InvariantCulture);
}
