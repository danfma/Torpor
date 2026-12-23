using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>The parentheses of a query's text, which do not change what an expression is.</summary>
internal static class Parentheses
{
    /// <summary>The expression inside every pair of parentheses around it.</summary>
    public static ExpressionSyntax Removed(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }
}
