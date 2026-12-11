using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Torpor.Sql.Schema;

/// <summary>
/// Reads the literals of a check constraint as PostgreSQL writes it back with
/// <c>pg_get_constraintdef</c> (ADR-0029, Decision 5): <c>CHECK ((status = ANY (ARRAY['a'::text, 'b'::text])))</c>
/// or <c>CHECK ((rank = ANY (ARRAY[0, 1, '-1'::integer])))</c>. A string literal is text, unless
/// it is cast to <c>smallint</c>, <c>integer</c> or <c>bigint</c>, which is how PostgreSQL writes a
/// negative constant; a bare number is an integer. Identifiers, quoted or not, are skipped.
/// </summary>
internal static class PostgreSqlCheckLiterals
{
    /// <summary>Reads the text and integer literals of a definition, in order.</summary>
    /// <param name="definition">The definition as PostgreSQL writes it.</param>
    /// <returns>The text literals, unquoted, and the integer literals.</returns>
    public static (List<string> Texts, List<long> Integers) Read(string definition)
    {
        var texts = new List<string>();
        var integers = new List<long>();
        var at = 0;

        while (at < definition.Length)
        {
            var current = definition[at];

            if (current == '\'')
            {
                var literal = Quoted(definition, ref at, '\'');

                if (
                    IsIntegerCast(CastAfter(definition, at))
                    && long.TryParse(
                        literal,
                        NumberStyles.AllowLeadingSign,
                        CultureInfo.InvariantCulture,
                        out var number
                    )
                )
                {
                    integers.Add(number);
                }
                else
                {
                    texts.Add(literal);
                }
            }
            else if (current == '"')
            {
                Quoted(definition, ref at, '"');
            }
            else if (char.IsLetter(current) || current == '_')
            {
                while (at < definition.Length && IsWordPart(definition[at]))
                {
                    at++;
                }
            }
            else if (char.IsAsciiDigit(current))
            {
                var start = at;

                while (at < definition.Length && char.IsAsciiDigit(definition[at]))
                {
                    at++;
                }

                // A decimal or an exponent is not an enum value.
                if (at < definition.Length && (definition[at] is '.' or 'e' or 'E'))
                {
                    while (
                        at < definition.Length
                        && (IsWordPart(definition[at]) || definition[at] == '.')
                    )
                    {
                        at++;
                    }

                    continue;
                }

                if (
                    long.TryParse(
                        definition.AsSpan(start, at - start),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var number
                    )
                )
                {
                    integers.Add(IsNegated(definition, start) ? -number : number);
                }
            }
            else
            {
                at++;
            }
        }

        return (texts, integers);
    }

    /// <summary>Reads a quoted run starting at <paramref name="at"/>, undoing doubled quotes, and moves past it.</summary>
    private static string Quoted(string text, ref int at, char quote)
    {
        var value = new StringBuilder();

        at++;

        while (at < text.Length)
        {
            if (text[at] == quote)
            {
                if (at + 1 < text.Length && text[at + 1] == quote)
                {
                    value.Append(quote);
                    at += 2;

                    continue;
                }

                at++;

                break;
            }

            value.Append(text[at]);
            at++;
        }

        return value.ToString();
    }

    /// <summary>The type name of a <c>::type</c> cast right after <paramref name="at"/>, or empty.</summary>
    private static ReadOnlySpan<char> CastAfter(string text, int at)
    {
        if (at + 1 >= text.Length || text[at] != ':' || text[at + 1] != ':')
        {
            return [];
        }

        var start = at + 2;
        var end = start;

        while (end < text.Length && IsWordPart(text[end]))
        {
            end++;
        }

        return text.AsSpan(start, end - start);
    }

    private static bool IsIntegerCast(ReadOnlySpan<char> type) =>
        type is "smallint" or "integer" or "bigint";

    /// <summary>A minus right before a number that follows an opening bracket, a comma or an operator is its sign.</summary>
    private static bool IsNegated(string text, int start)
    {
        if (start == 0 || text[start - 1] != '-')
        {
            return false;
        }

        for (var before = start - 2; before >= 0; before--)
        {
            if (!char.IsWhiteSpace(text[before]))
            {
                return text[before] is '(' or '[' or ',' or '=';
            }
        }

        return true;
    }

    private static bool IsWordPart(char character) =>
        char.IsLetterOrDigit(character) || character is '_' or '$';
}
