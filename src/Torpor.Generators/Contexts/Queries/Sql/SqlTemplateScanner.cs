using System.Collections.Generic;
using System.Text;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Reads the text of a <c>[Sql]</c> query for what it must replace, and nothing else (ADR-0023,
/// Decision 6): placeholders (<c>{...}</c>, with <c>{{</c> and <c>}}</c> for a brace) and
/// <c>:name</c> parameters. It never parses SQL. It skips, copying them unchanged, the regions in
/// which neither means anything: single-quoted strings (<c>''</c> doubled, and <c>E'...'</c> with
/// backslash escapes), double-quoted identifiers, <c>--</c> comments, <c>/* */</c> comments (nested)
/// and dollar-quoted strings. A <c>:</c> starts a parameter only when a letter or <c>_</c> follows
/// and no <c>:</c> precedes, so <c>::</c> stays a cast and <c>:=</c> and <c>[1:2]</c> are left alone.
/// It never throws: text it cannot make sense of becomes a part that says so.
/// </summary>
internal static class SqlTemplateScanner
{
    public static IReadOnlyList<SqlPart> Scan(string text)
    {
        var parts = new List<SqlPart>();
        var literal = new StringBuilder();
        var literalStart = 0;
        var position = 0;

        void Flush()
        {
            if (literal.Length > 0)
            {
                parts.Add(new SqlText(literal.ToString(), literalStart, position - literalStart));
                literal.Clear();
            }
        }

        while (position < text.Length)
        {
            var current = text[position];
            var skipped = SkippedRegionEnd(text, position);

            if (skipped > position)
            {
                Take(text, position, skipped);

                continue;
            }

            if (current == '{' && Next(text, position) == '{')
            {
                Add("{", 2);

                continue;
            }

            if (current == '}' && Next(text, position) == '}')
            {
                Add("}", 2);

                continue;
            }

            if (current == '{')
            {
                Flush();

                var placeholder = PlaceholderAt(text, position);

                parts.Add(placeholder);
                position += placeholder.Length;
                literalStart = position;

                continue;
            }

            if (current == '}')
            {
                Flush();
                parts.Add(new SqlStrayBrace(position, 1));
                position++;
                literalStart = position;

                continue;
            }

            if (IsParameterStart(text, position))
            {
                Flush();

                var parameter = ParameterAt(text, position);

                parts.Add(parameter);
                position += parameter.Length;
                literalStart = position;

                continue;
            }

            Take(text, position, position + 1);
        }

        Flush();

        return parts;

        void Take(string source, int from, int to)
        {
            if (literal.Length == 0)
            {
                literalStart = from;
            }

            literal.Append(source, from, to - from);
            position = to;
        }

        // A brace that stands for itself: it is one character of the SQL and two of the text.
        void Add(string value, int length)
        {
            if (literal.Length == 0)
            {
                literalStart = position;
            }

            literal.Append(value);
            position += length;
        }
    }

    private static SqlPart PlaceholderAt(string text, int start)
    {
        for (var index = start + 1; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '}':
                    return new SqlPlaceholder(
                        text.Substring(start + 1, index - start - 1),
                        start,
                        index - start + 1
                    );
                case '{':
                case '\n':
                case '\r':
                    return Unclosed(text, start, index);
            }
        }

        return Unclosed(text, start, text.Length);
    }

    private static SqlUnclosedPlaceholder Unclosed(string text, int start, int end) =>
        new SqlUnclosedPlaceholder(text.Substring(start, end - start), start, end - start);

    private static SqlParameterName ParameterAt(string text, int start)
    {
        var end = start + 1;

        while (end < text.Length && IsNameCharacter(text[end]))
        {
            end++;
        }

        return new SqlParameterName(text.Substring(start + 1, end - start - 1), start, end - start);
    }

    private static bool IsParameterStart(string text, int position) =>
        text[position] == ':'
        && position + 1 < text.Length
        && (char.IsLetter(text[position + 1]) || text[position + 1] == '_')
        && (position == 0 || text[position - 1] != ':');

    private static bool IsNameCharacter(char character) =>
        char.IsLetterOrDigit(character) || character == '_';

    private static char Next(string text, int position) =>
        position + 1 < text.Length ? text[position + 1] : '\0';

    /// <summary>
    /// The end of the region that starts at <paramref name="position"/>, or <paramref name="position"/>
    /// itself when none does. A region that is never closed runs to the end of the text.
    /// </summary>
    private static int SkippedRegionEnd(string text, int position)
    {
        var current = text[position];

        if (current == '\'')
        {
            return QuotedEnd(
                text,
                position,
                '\'',
                backslashEscapes: IsEscapeString(text, position)
            );
        }

        if (current == '"')
        {
            return QuotedEnd(text, position, '"', backslashEscapes: false);
        }

        if (current == '-' && Next(text, position) == '-')
        {
            return LineCommentEnd(text, position);
        }

        if (current == '/' && Next(text, position) == '*')
        {
            return BlockCommentEnd(text, position);
        }

        return current == '$' ? DollarQuotedEnd(text, position) : position;
    }

    /// <summary>An <c>E'...'</c> string, whose backslash escapes a quote: the <c>E</c> must not be the end of a longer name.</summary>
    private static bool IsEscapeString(string text, int quote) =>
        quote > 0
        && text[quote - 1] is 'E' or 'e'
        && (quote == 1 || !IsNameCharacter(text[quote - 2]));

    private static int QuotedEnd(string text, int start, char quote, bool backslashEscapes)
    {
        var index = start + 1;

        while (index < text.Length)
        {
            if (backslashEscapes && text[index] == '\\')
            {
                index += 2;

                continue;
            }

            if (text[index] == quote)
            {
                if (Next(text, index) == quote)
                {
                    index += 2;

                    continue;
                }

                return index + 1;
            }

            index++;
        }

        return text.Length;
    }

    private static int LineCommentEnd(string text, int start)
    {
        var end = text.IndexOf('\n', start);

        return end < 0 ? text.Length : end;
    }

    /// <summary>A <c>/* */</c> comment, which nests as PostgreSQL's does.</summary>
    private static int BlockCommentEnd(string text, int start)
    {
        var depth = 0;
        var index = start;

        while (index < text.Length)
        {
            if (text[index] == '/' && Next(text, index) == '*')
            {
                depth++;
                index += 2;
            }
            else if (text[index] == '*' && Next(text, index) == '/')
            {
                depth--;
                index += 2;

                if (depth == 0)
                {
                    return index;
                }
            }
            else
            {
                index++;
            }
        }

        return text.Length;
    }

    /// <summary>
    /// A <c>$tag$...$tag$</c> string. A <c>$</c> inside a name (<c>a$b</c>) or before a digit (a
    /// positional parameter) starts none.
    /// </summary>
    private static int DollarQuotedEnd(string text, int start)
    {
        if (start > 0 && (IsNameCharacter(text[start - 1]) || text[start - 1] == '$'))
        {
            return start;
        }

        var index = start + 1;

        while (index < text.Length && text[index] != '$')
        {
            var character = text[index];

            if (!IsNameCharacter(character) || (index == start + 1 && char.IsDigit(character)))
            {
                return start;
            }

            index++;
        }

        if (index >= text.Length)
        {
            return start;
        }

        var tag = text.Substring(start, index - start + 1);
        var close = text.IndexOf(tag, index + 1, System.StringComparison.Ordinal);

        return close < 0 ? text.Length : close + tag.Length;
    }
}
