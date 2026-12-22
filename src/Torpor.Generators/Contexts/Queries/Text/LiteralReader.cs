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
            || TypeOf(literal.Token.Value) is not { } type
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
            QueryTextReader.RangeOf(expression)
        );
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
