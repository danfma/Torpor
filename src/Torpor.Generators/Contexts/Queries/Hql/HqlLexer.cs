using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries.Hql;

/// <summary>Splits HQL text into tokens; a character outside the subset is a syntax error.</summary>
internal static class HqlLexer
{
    public static List<HqlToken> Tokenize(string text)
    {
        var tokens = new List<HqlToken>();
        var index = 0;

        while (index < text.Length)
        {
            var character = text[index];

            if (char.IsWhiteSpace(character))
            {
                index++;

                continue;
            }

            var token = TokenAt(text, index);
            tokens.Add(token);
            index = token.End;
        }

        tokens.Add(new HqlToken(HqlTokenKind.End, "", text.Length));

        return tokens;
    }

    private static HqlToken TokenAt(string text, int start)
    {
        var character = text[start];

        if (IsIdentifierStart(character))
        {
            return new HqlToken(HqlTokenKind.Identifier, Word(text, start), start);
        }

        if (character == ':' && start + 1 < text.Length && IsIdentifierStart(text[start + 1]))
        {
            return new HqlToken(HqlTokenKind.Parameter, ":" + Word(text, start + 1), start);
        }

        if (char.IsDigit(character) || character == '\'')
        {
            return new HqlToken(HqlTokenKind.Literal, LiteralAt(text, start), start);
        }

        var pair = start + 1 < text.Length ? text.Substring(start, 2) : "";

        return pair is "<>" or "!=" or "<=" or ">="
            ? new HqlToken(HqlTokenKind.Operator, pair, start)
            : character switch
            {
                '=' or '<' or '>' => new HqlToken(
                    HqlTokenKind.Operator,
                    character.ToString(),
                    start
                ),
                '.' => new HqlToken(HqlTokenKind.Dot, ".", start),
                ',' => new HqlToken(HqlTokenKind.Comma, ",", start),
                '(' => new HqlToken(HqlTokenKind.OpenParenthesis, "(", start),
                ')' => new HqlToken(HqlTokenKind.CloseParenthesis, ")", start),
                _ => throw HqlParser.Syntax($"unexpected character '{character}'", start, 1),
            };
    }

    private static string Word(string text, int start)
    {
        var end = start;

        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
        {
            end++;
        }

        return text.Substring(start, end - start);
    }

    private static string LiteralAt(string text, int start)
    {
        var end = start + 1;

        if (text[start] == '\'')
        {
            while (end < text.Length && text[end] != '\'')
            {
                end++;
            }

            return text.Substring(start, System.Math.Min(end + 1, text.Length) - start);
        }

        while (end < text.Length && (char.IsDigit(text[end]) || text[end] == '.'))
        {
            end++;
        }

        return text.Substring(start, end - start);
    }

    private static bool IsIdentifierStart(char character) =>
        char.IsLetter(character) || character == '_';
}
