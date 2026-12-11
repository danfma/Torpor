using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Reads the text between the braces of a placeholder into its form (ADR-0023, Decision 6): the
/// whole grammar, and no more. Nothing here needs a mapping, so it can say which names a query
/// writes before any is looked up.
/// </summary>
internal static class PlaceholderReader
{
    private const string Forms =
        "write {Entity}, {Entity alias}, {Entity.Member}, {alias.Member}, {alias.*} or {Entity.*}";

    public static PlaceholderForm Read(string body)
    {
        if (body.Length == 0 || !body.All(IsPlaceholderCharacter))
        {
            return Malformed(body);
        }

        if (body.Contains(' '))
        {
            return ReadTableWithAlias(body);
        }

        if (body.EndsWith(".*", System.StringComparison.Ordinal))
        {
            var qualifier = body.Substring(0, body.Length - 2);

            return IsIdentifier(qualifier) ? new ColumnsForm(qualifier) : Malformed(body);
        }

        if (body.Contains('*') || !body.Split('.').All(IsIdentifier))
        {
            return Malformed(body);
        }

        return body.Contains('.') ? new DottedForm(body) : new TableForm(body, null);
    }

    /// <summary>The names a placeholder may name an entity by: its entity text, or the first part of a dotted one and the whole of it.</summary>
    public static IEnumerable<string> NamesIn(PlaceholderForm form) =>
        form switch
        {
            TableForm table => [table.Entity],
            ColumnsForm columns => [columns.Qualifier],
            DottedForm dotted => [dotted.Text.Split('.')[0], dotted.Text],
            _ => [],
        };

    /// <summary>The message of a placeholder that is none of the forms; <paramref name="written"/> is the text as the query has it, braces included.</summary>
    public static string MalformedMessage(string written) =>
        $"'{written}' is not a placeholder; {Forms}";

    private static PlaceholderForm ReadTableWithAlias(string body)
    {
        var parts = body.Split(' ');

        return parts.Length == 2 && parts[0].Split('.').All(IsIdentifier) && IsIdentifier(parts[1])
            ? new TableForm(parts[0], parts[1])
            : Malformed(body);
    }

    private static MalformedForm Malformed(string body) => new(MalformedMessage("{" + body + "}"));

    private static bool IsPlaceholderCharacter(char character) =>
        character is >= 'a' and <= 'z'
        || character is >= 'A' and <= 'Z'
        || character is >= '0' and <= '9'
        || character is '_' or '.' or '*' or ' ';

    /// <summary>An identifier of ASCII letters, digits and <c>_</c>, not starting with a digit.</summary>
    public static bool IsIdentifier(string text) =>
        text.Length > 0
        && !(text[0] is >= '0' and <= '9')
        && text.All(character =>
            character is >= 'a' and <= 'z'
            || character is >= 'A' and <= 'Z'
            || character is >= '0' and <= '9'
            || character == '_'
        );
}
