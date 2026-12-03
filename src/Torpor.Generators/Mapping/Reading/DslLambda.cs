using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// A single-parameter lambda passed to the DSL, written <c>x =&gt; …</c> or <c>(x) =&gt; …</c>; its
/// body is either an expression or a block.
/// </summary>
internal readonly record struct DslLambda(
    string Parameter,
    ExpressionSyntax? ExpressionBody,
    BlockSyntax? Block
)
{
    /// <summary>The lambda; null when the expression is not a single-parameter lambda.</summary>
    public static DslLambda? Of(ExpressionSyntax? expression) =>
        expression switch
        {
            SimpleLambdaExpressionSyntax simple => new DslLambda(
                simple.Parameter.Identifier.ValueText,
                simple.ExpressionBody,
                simple.Block
            ),
            ParenthesizedLambdaExpressionSyntax
            {
                ParameterList.Parameters.Count: 1
            } parenthesized => new DslLambda(
                parenthesized.ParameterList.Parameters[0].Identifier.ValueText,
                parenthesized.ExpressionBody,
                parenthesized.Block
            ),
            _ => null,
        };
}
