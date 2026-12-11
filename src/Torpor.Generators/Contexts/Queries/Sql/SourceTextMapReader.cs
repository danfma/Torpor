using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Builds the <see cref="SourceTextMap"/> of an attribute's string argument from its syntax: the
/// literals it is made of, in order, joined by <c>+</c>. It reads syntax that may be half typed, so
/// anything it does not recognise is simply not mapped.
/// </summary>
internal static class SourceTextMapReader
{
    public static SourceTextMap Of(ExpressionSyntax argument)
    {
        var segments = new List<TextSegment>();

        Collect(argument, segments, 0);

        return new SourceTextMap(SourceAnchor.Of(argument), EquatableArray.From(segments));
    }

    /// <summary>Adds the segments of an expression whose text starts at <paramref name="offset"/>; returns where its text ends, or -1 when its length is not known.</summary>
    private static int Collect(ExpressionSyntax expression, List<TextSegment> segments, int offset)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax parenthesized:
                return Collect(parenthesized.Expression, segments, offset);

            case LiteralExpressionSyntax
            {
                RawKind: (int)SyntaxKind.StringLiteralExpression
            } literal:
                return Literal(literal.Token, segments, offset);

            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum:
                var left = Collect(sum.Left, segments, offset);

                return left < 0 ? -1 : Collect(sum.Right, segments, left);

            default:
                return -1;
        }
    }

    /// <summary>The text of a literal token, mapped when its characters are written as they are.</summary>
    private static int Literal(SyntaxToken token, List<TextSegment> segments, int offset)
    {
        var value = token.ValueText;

        if (QuotesBefore(token) is var open and >= 0)
        {
            segments.Add(new TextSegment(offset, value.Length, token.SpanStart + open));
        }

        return offset + value.Length;
    }

    /// <summary>
    /// How many characters come before the text in the literal when the literal writes every
    /// character as it is (so its written length is its value's plus the quotes); -1 when it does
    /// not: an escape, a <c>""</c> in a verbatim literal, a multi-line raw literal, which trims its
    /// indentation.
    /// </summary>
    private static int QuotesBefore(SyntaxToken token)
    {
        var text = token.Text;
        var value = token.ValueText;

        if (token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken))
        {
            var quotes = 0;

            while (quotes < text.Length && text[quotes] == '"')
            {
                quotes++;
            }

            return text.Length == value.Length + (2 * quotes) ? quotes : -1;
        }

        if (!token.IsKind(SyntaxKind.StringLiteralToken))
        {
            return -1;
        }

        if (text.StartsWith("@", System.StringComparison.Ordinal))
        {
            return text.Length == value.Length + 3 ? 2 : -1;
        }

        return text.Length == value.Length + 2 ? 1 : -1;
    }
}
