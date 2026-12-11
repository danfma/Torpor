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
/// A string, quoted identifier, block comment or dollar-quoted string that is never closed becomes a
/// part that says so. It never throws: text it cannot make sense of becomes a part that says so.
/// </summary>
internal sealed class SqlTemplateScanner
{
    private readonly string _text;
    private readonly List<SqlPart> _parts = [];
    private readonly StringBuilder _literal = new();

    private int _literalStart;
    private int _position;

    private SqlTemplateScanner(string text) => _text = text;

    public static IReadOnlyList<SqlPart> Scan(string text) => new SqlTemplateScanner(text).Read();

    private List<SqlPart> Read()
    {
        while (_position < _text.Length)
        {
            var current = _text[_position];
            var skipped = SkippedRegionEnd(_text, _position, out var closed);

            if (skipped > _position && !closed)
            {
                AddPart(
                    new SqlUnclosedRegion(RegionName(current), _position, _text.Length - _position)
                );
            }
            else if (skipped > _position)
            {
                Take(skipped);
            }
            else if (current == '{' && Next(_text, _position) == '{')
            {
                AddBrace("{");
            }
            else if (current == '}' && Next(_text, _position) == '}')
            {
                AddBrace("}");
            }
            else if (current == '{')
            {
                AddPart(PlaceholderAt(_text, _position));
            }
            else if (current == '}')
            {
                AddPart(new SqlStrayBrace(_position, 1));
            }
            else if (IsParameterStart(_text, _position))
            {
                AddPart(ParameterAt(_text, _position));
            }
            else
            {
                Take(_position + 1);
            }
        }

        FlushLiteral();

        return _parts;
    }

    /// <summary>Ends the SQL text before a part and adds the part, which the position then moves over.</summary>
    private void AddPart(SqlPart part)
    {
        FlushLiteral();
        _parts.Add(part);
        _position += part.Length;
        _literalStart = _position;
    }

    /// <summary>Copies the text up to <paramref name="end"/> as SQL.</summary>
    private void Take(int end)
    {
        if (_literal.Length == 0)
        {
            _literalStart = _position;
        }

        _literal.Append(_text, _position, end - _position);
        _position = end;
    }

    /// <summary>A brace that stands for itself: one character of the SQL and two of the text.</summary>
    private void AddBrace(string value)
    {
        if (_literal.Length == 0)
        {
            _literalStart = _position;
        }

        _literal.Append(value);
        _position += 2;
    }

    private void FlushLiteral()
    {
        if (_literal.Length == 0)
        {
            return;
        }

        _parts.Add(new SqlText(_literal.ToString(), _literalStart, _position - _literalStart));
        _literal.Clear();
    }

    private static string RegionName(char opening) =>
        opening switch
        {
            '\'' => "string",
            '"' => "quoted identifier",
            '/' => "comment",
            _ => "dollar-quoted string",
        };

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
    private static int SkippedRegionEnd(string text, int position, out bool closed)
    {
        var end = UnclosedAsMinusOne(text, position);

        closed = end >= 0;

        return closed ? end : text.Length;
    }

    /// <summary>
    /// The end of the region that starts at the position; the position itself when none does; -1
    /// when the region is never closed. A line comment ends at its line or the end of the text.
    /// </summary>
    private static int UnclosedAsMinusOne(string text, int position)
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
        && (text[quote - 1] is 'E' or 'e')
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

        return -1;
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

        return -1;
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

        return close < 0 ? -1 : close + tag.Length;
    }
}
