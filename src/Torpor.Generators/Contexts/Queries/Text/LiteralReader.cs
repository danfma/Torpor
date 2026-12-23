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
            || !IsAccepted(literal)
            || TypeOf(literal.Token.Value) is not { } unsigned
            || (negated ? NegatedTypeOf(literal.Token, unsigned) : unsigned) is not { } type
        )
        {
            return null;
        }

        var code = literal.Token.Value switch
        {
            string text => SymbolDisplay.FormatLiteral(text, quote: true),
            bool => literal.Token.Text,
            // C# warns on a lowercase 'l', and the generated file is not the user's to edit.
            _ => (negated ? "-" : "") + literal.Token.Text.Replace('l', 'L'),
        };

        return new LiteralOperand(
            type,
            code,
            expression.ToString(),
            SyntaxRanges.RangeOf(expression)
        );
    }

    /// <summary>
    /// The kinds are listed, since others carry a value that is not what C# reads: <c>default</c>
    /// has the text "default" and a UTF-8 string is a span of bytes.
    /// </summary>
    private static bool IsAccepted(LiteralExpressionSyntax literal) =>
        literal.Kind()
            is SyntaxKind.StringLiteralExpression
                or SyntaxKind.NumericLiteralExpression
                or SyntaxKind.TrueLiteralExpression
                or SyntaxKind.FalseLiteralExpression;

    /// <summary>
    /// The type C# gives a number under a minus sign, which is not always the type of the number.
    /// An unsigned number is a <c>long</c>, and a <c>ulong</c> cannot be negated. Two decimal
    /// numbers written without <c>u</c> are the exceptions: <c>2147483648</c> is then an
    /// <c>int</c> and <c>9223372036854775808</c> a <c>long</c>, their types' smallest values.
    /// </summary>
    private static string? NegatedTypeOf(SyntaxToken number, string type)
    {
        var isPlain = number.Text.IndexOfAny(['u', 'U', 'x', 'X', 'b', 'B']) < 0;

        return number.Value switch
        {
            2147483648u when isPlain => "int",
            9223372036854775808ul when isPlain => "long",
            uint => "long",
            ulong => null,
            _ => type,
        };
    }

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
