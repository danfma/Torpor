using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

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
                segments.AddRange(LiteralSegments.Of(literal.Token, offset));

                return offset + literal.Token.ValueText.Length;

            case BinaryExpressionSyntax { RawKind: (int)SyntaxKind.AddExpression } sum:
                var left = Collect(sum.Left, segments, offset);

                return left < 0 ? -1 : Collect(sum.Right, segments, left);

            default:
                return -1;
        }
    }
}
