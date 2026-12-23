using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The segments of one string literal token: each character of its value with where the token
/// writes it. The value is rebuilt on the way and compared with the compiler's own; a literal the
/// two disagree on (one typed halfway) gives no segment, so nothing is located in the wrong place.
/// </summary>
internal static class LiteralSegments
{
    public static IReadOnlyList<TextSegment> Of(SyntaxToken token, int offset)
    {
        var text = token.Text;
        var walk = new Walk(text, offset, token.SpanStart);

        if (token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken))
        {
            ReadLines(walk);
        }
        else if (token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken))
        {
            var quotes = QuotesIn(text);
            walk.Copy(quotes, text.Length - quotes);
        }
        else if (token.IsKind(SyntaxKind.StringLiteralToken))
        {
            if (text.StartsWith("@", StringComparison.Ordinal))
            {
                ReadVerbatim(walk);
            }
            else
            {
                ReadEscaped(walk);
            }
        }

        return walk.Value == token.ValueText ? walk.Segments : [];
    }

    private static int QuotesIn(string text)
    {
        var quotes = 0;

        while (quotes < text.Length && text[quotes] == '"')
        {
            quotes++;
        }

        return quotes;
    }

    private static void ReadVerbatim(Walk walk)
    {
        var end = walk.Text.Length - 1;

        for (var i = 2; i < end; i++)
        {
            if (walk.Text[i] == '"' && i + 1 < end && walk.Text[i + 1] == '"')
            {
                walk.Produce("\"", i, 2);
                i++;
            }
            else
            {
                walk.Copy(i, i + 1);
            }
        }
    }

    private static void ReadEscaped(Walk walk)
    {
        var end = walk.Text.Length - 1;
        var i = 1;

        while (i < end)
        {
            if (walk.Text[i] != '\\' || i + 1 >= end)
            {
                walk.Copy(i, i + 1);
                i++;

                continue;
            }

            var (value, length) = EscapeAt(walk.Text, i, end);
            walk.Produce(value, i, length);
            i += length;
        }
    }

    /// <summary>What the escape at <paramref name="start"/> produces and how many characters write it.</summary>
    private static (string Value, int Length) EscapeAt(string text, int start, int end)
    {
        var letter = text[start + 1];

        var simple = letter switch
        {
            '0' => "\0",
            'a' => "\a",
            'b' => "\b",
            'e' => "\u001b",
            'f' => "\f",
            'n' => "\n",
            'r' => "\r",
            't' => "\t",
            'v' => "\v",
            _ => null,
        };

        if (simple is not null)
        {
            return (simple, 2);
        }

        var (fewest, most) = letter switch
        {
            'u' => (4, 4),
            'U' => (8, 8),
            'x' => (1, 4),
            _ => (0, 0),
        };

        if (most == 0)
        {
            return (letter.ToString(), 2);
        }

        var digits = 0;

        while (
            digits < most && start + 2 + digits < end && Uri.IsHexDigit(text[start + 2 + digits])
        )
        {
            digits++;
        }

        if (
            digits < fewest
            || !int.TryParse(
                text.Substring(start + 2, digits),
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out var code
            )
            || code is < 0 or > 0x10FFFF
        )
        {
            return ("", 2 + digits);
        }

        var value = code <= 0xFFFF ? ((char)code).ToString() : char.ConvertFromUtf32(code);

        return (value, 2 + digits);
    }

    /// <summary>
    /// A multi-line raw literal: the lines between the two lines of quotes, each without the
    /// indentation of the closing one, and without the last line's end.
    /// </summary>
    private static void ReadLines(Walk walk)
    {
        var text = walk.Text;
        var quotes = QuotesIn(text);
        var closing = text.Length - quotes;
        var lines = LinesOf(text);

        if (lines.Count < 3 || lines[lines.Count - 1].Start > closing)
        {
            return;
        }

        var indentation = closing - lines[lines.Count - 1].Start;

        for (var i = 1; i < lines.Count - 1; i++)
        {
            var (start, end, next) = lines[i];
            walk.Copy(Math.Min(start + indentation, end), end);

            if (i < lines.Count - 2)
            {
                walk.Copy(end, next);
            }
        }
    }

    /// <summary>Each line of the text: where it starts, where its characters end and where the next one starts.</summary>
    private static List<(int Start, int End, int Next)> LinesOf(string text)
    {
        var lines = new List<(int, int, int)>();
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            if (!SyntaxFacts.IsNewLine(text[i]))
            {
                continue;
            }

            var next =
                text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? i + 2 : i + 1;

            lines.Add((start, i, next));
            start = next;
            i = next - 1;
        }

        lines.Add((start, text.Length, text.Length));

        return lines;
    }

    /// <summary>The value rebuilt so far and the segments that place it, neighbours written as they are joined.</summary>
    private sealed class Walk(string text, int offset, int sourceStart)
    {
        private readonly StringBuilder _value = new();
        private readonly List<TextSegment> _segments = [];

        public string Text => text;

        public string Value => _value.ToString();

        public IReadOnlyList<TextSegment> Segments => _segments;

        /// <summary>The characters from <paramref name="from"/> to <paramref name="to"/>, written as they are.</summary>
        public void Copy(int from, int to)
        {
            if (to > from)
            {
                Produce(text.Substring(from, to - from), from, to - from);
            }
        }

        public void Produce(string value, int from, int length)
        {
            var segment = new TextSegment(
                offset + _value.Length,
                value.Length,
                sourceStart + from,
                length
            );

            _value.Append(value);

            if (
                segment.IsWrittenAsItIs
                && _segments.Count > 0
                && _segments[_segments.Count - 1] is { IsWrittenAsItIs: true } last
                && last.SourceStart + last.SourceLength == segment.SourceStart
            )
            {
                _segments[_segments.Count - 1] = last with
                {
                    Length = last.Length + segment.Length,
                    SourceLength = last.SourceLength + segment.SourceLength,
                };

                return;
            }

            _segments.Add(segment);
        }
    }
}
