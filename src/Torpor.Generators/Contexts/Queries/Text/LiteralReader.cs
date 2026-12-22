using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>Reads a <c>bool</c>, number or string literal; <see langword="null"/> for anything else.</summary>
internal static class LiteralReader
{
    public static LiteralOperand? Read(ExpressionSyntax expression)
    {
        var negated =
            expression is PrefixUnaryExpressionSyntax prefix
            && prefix.IsKind(SyntaxKind.UnaryMinusExpression)
            && prefix.Operand.IsKind(SyntaxKind.NumericLiteralExpression);

        var written = negated ? ((PrefixUnaryExpressionSyntax)expression).Operand : expression;

        if (
            written is not LiteralExpressionSyntax literal
            // A UTF-8 string has a string's value and is a span of bytes to C#.
            || literal.IsKind(SyntaxKind.Utf8StringLiteralExpression)
            || TypeOf(literal.Token.Value) is not { } unsigned
            || (negated ? NegatedTypeOf(literal.Token.Value, unsigned) : unsigned) is not { } type
        )
        {
            return null;
        }

        var code = literal.Token.Value switch
        {
            string text => SymbolDisplay.FormatLiteral(text, quote: true),
            bool => literal.Token.Text,
            _ => (negated ? "-" : "") + literal.Token.Text,
        };

        return new LiteralOperand(
            type,
            code,
            expression.ToString(),
            SyntaxRanges.RangeOf(expression)
        );
    }

    /// <summary>
    /// The type C# gives a number under a minus sign, which is not always the type of the number:
    /// <c>2147483648</c> negated is an <c>int</c>, any other <c>uint</c> negated a <c>long</c>,
    /// and a <c>ulong</c> cannot be negated, save the one that is <c>long</c>'s smallest.
    /// </summary>
    private static string? NegatedTypeOf(object? value, string type) =>
        value switch
        {
            uint and 2147483648u => "int",
            uint => "long",
            ulong and 9223372036854775808ul => "long",
            ulong => null,
            _ => type,
        };

    private static string? TypeOf(object? value) =>
        value switch
        {
            bool => "bool",
            string => "string",
            int => "int",
            uint => "uint",
            long => "long",
            ulong => "ulong",
            float => "float",
            double => "double",
            decimal => "decimal",
            _ => null,
        };
}
