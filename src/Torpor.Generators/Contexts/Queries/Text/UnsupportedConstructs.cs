using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// TORP0092 for each construct C# accepts in a query and <c>[Query]</c> does not: what it is
/// called, what to write instead, and the token it is reported on.
/// </summary>
internal static class UnsupportedConstructs
{
    public static QueryFinding Of(QueryClauseSyntax clause) =>
        clause switch
        {
            JoinClauseSyntax join => At(join.JoinKeyword, "'join'", "write the join in [Sql]"),
            LetClauseSyntax let => At(
                let.LetKeyword,
                "'let'",
                "repeat the expression where it is used"
            ),
            FromClauseSyntax from => At(
                from.FromKeyword,
                "a second 'from'",
                "write the join in [Sql]"
            ),
            OrderByClauseSyntax orderBy => At(
                orderBy.OrderByKeyword,
                "a second 'orderby'",
                "write one 'orderby' with its keys separated by commas"
            ),
            _ => At(clause.GetFirstToken(), $"'{clause}'", null),
        };

    /// <summary>What a query ends with other than <c>select</c> of its range variable, or <see langword="null"/>.</summary>
    public static QueryFinding? Ending(QueryBodySyntax body, string variable)
    {
        var instead = $"write 'select {variable}'";

        if (body.SelectOrGroup is GroupClauseSyntax group)
        {
            return At(group.GroupKeyword, "'group'", instead);
        }

        var selected = ((SelectClauseSyntax)body.SelectOrGroup).Expression;

        if (selected is not IdentifierNameSyntax name || name.Identifier.ValueText != variable)
        {
            return Of(selected, $"the projection '{selected}'", instead);
        }

        return body.Continuation is { } continuation
            ? At(continuation.IntoKeyword, "'into'", $"end the query at 'select {variable}'")
            : null;
    }

    /// <summary>A condition that compares nothing: a member or a name alone.</summary>
    public static QueryFinding NoComparison(ExpressionSyntax expression, string variable) =>
        Of(
            expression,
            $"'{expression}' as a condition",
            $"compare it, as in '{variable}.Member == value'"
        );

    /// <param name="expression">The expression that is not translated.</param>
    /// <param name="variable">The range variable, which tells what reads the row.</param>
    public static QueryFinding Of(ExpressionSyntax expression, string variable) =>
        expression switch
        {
            MemberAccessExpressionSyntax
                when expression.DescendantNodes().OfType<AliasQualifiedNameSyntax>().Any() => Of(
                expression,
                $"'{expression}'",
                "write the name without 'global::'"
            ),
            BinaryExpressionSyntax binary => At(
                binary.OperatorToken,
                $"'{binary.OperatorToken.Text}'",
                InsteadOf(binary)
            ),
            AssignmentExpressionSyntax assignment => At(
                assignment.OperatorToken,
                $"'{assignment.OperatorToken.Text}'",
                "write '==' to compare"
            ),
            IsPatternExpressionSyntax pattern => At(
                pattern.IsKeyword,
                "'is'",
                "write '== null' or '!= null', and '==' for a value"
            ),
            InvocationExpressionSyntax call => Of(
                CalledName(call),
                $"'{call}'",
                InsteadOf(call, variable)
            ),
            LiteralExpressionSyntax literal
                when literal.IsKind(SyntaxKind.DefaultLiteralExpression) => Of(
                literal,
                "'default'",
                "write the value itself, or 'null'"
            ),
            LiteralExpressionSyntax literal => Of(
                literal,
                $"the literal '{literal}'",
                "pass it as a parameter of the method"
            ),
            PrefixUnaryExpressionSyntax prefix when prefix.Operand is LiteralExpressionSyntax => Of(
                prefix,
                $"the literal '{prefix}'",
                "pass it as a parameter of the method"
            ),
            ConditionalExpressionSyntax conditional => At(
                conditional.QuestionToken,
                "a conditional",
                "choose the value before the call, or write criteria by hand over Query()"
            ),
            CastExpressionSyntax cast => Of(cast, $"the cast '{cast}'", "remove it"),
            ElementAccessExpressionSyntax indexer => Of(
                indexer,
                $"the indexer '{indexer}'",
                "pass the element as a parameter of the method"
            ),
            LambdaExpressionSyntax lambda => At(lambda.ArrowToken, "a lambda", null),
            ConditionalAccessExpressionSyntax access => At(
                access.OperatorToken,
                "'?.'",
                "write '.' to reach a component's field, since SQL already reads null through; test anything else in [Sql]"
            ),
            _ => Of(expression, $"'{expression}'", null),
        };

    public static QueryFinding Of(SyntaxNode node, string construct, string? instead) =>
        Finding(SyntaxRanges.RangeOf(node), construct, instead);

    private static QueryFinding At(SyntaxToken token, string construct, string? instead) =>
        Finding(SyntaxRanges.RangeOf(token), construct, instead);

    private static QueryFinding Finding(TextRange range, string construct, string? instead) =>
        QueryFinding.Of(
            ContextDiagnostics.UnsupportedInQuery,
            range,
            construct,
            instead is null ? "" : "; " + instead
        );

    private static SyntaxNode CalledName(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access ? access.Name : call.Expression;

    /// <summary>
    /// The advice for a call: <c>==</c> for an <c>Equals</c> of one argument, <c>values.Contains</c>
    /// for the static form of <c>Contains</c>, and <c>trim</c> for <c>Trim</c>. The last does not
    /// mean the same, since SQL's removes spaces only, and the advice says so.
    /// </summary>
    private static string InsteadOf(InvocationExpressionSyntax call, string variable)
    {
        var access = call.Expression as MemberAccessExpressionSyntax;
        var method = access?.Name.Identifier.ValueText;
        var arguments = call.ArgumentList.Arguments;

        if (method == "Equals" && arguments.Count == 1)
        {
            return "write '=='";
        }

        if (
            method == "Contains"
            && arguments.Count == 2
            && !Reads(access!.Expression, variable)
            && !Reads(arguments[0], variable)
            && Reads(arguments[1], variable)
        )
        {
            return $"write 'values.Contains({variable}.Member)', where 'values' is a parameter";
        }

        if (method == "Trim" && arguments.Count == 0 && Reads(access!.Expression, variable))
        {
            return $"write 'trim({Suggested(access.Expression)})', which removes only spaces, while C# Trim() also removes tabs, line breaks and other white space, and which takes no column with a converter";
        }

        return Reads(call, variable)
            ? "a call that reads the row is not translated; write the test in [Sql]"
            : "compute the value before the call and pass it as a parameter";
    }

    /// <summary>
    /// The receiver as a query takes it: without any <c>!</c> of C#, and without the parentheses
    /// around the whole.
    /// </summary>
    private static ExpressionSyntax Suggested(ExpressionSyntax receiver)
    {
        var forgiving = receiver
            .DescendantNodesAndSelf()
            .OfType<PostfixUnaryExpressionSyntax>()
            .Where(node => node.IsKind(SyntaxKind.SuppressNullableWarningExpression));

        var plain = receiver.ReplaceNodes(forgiving, (_, rewritten) => rewritten.Operand);

        while (plain is ParenthesizedExpressionSyntax parenthesized)
        {
            plain = parenthesized.Expression;
        }

        return plain;
    }

    public static bool Reads(SyntaxNode node, string variable) =>
        node.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Any(name => name.Identifier.ValueText == variable);

    private static string? InsteadOf(BinaryExpressionSyntax binary) =>
        binary.Kind() switch
        {
            SyntaxKind.BitwiseAndExpression => "write '&&'",
            SyntaxKind.BitwiseOrExpression => "write '||'",
            SyntaxKind.AddExpression
            or SyntaxKind.SubtractExpression
            or SyntaxKind.MultiplyExpression
            or SyntaxKind.DivideExpression
            or SyntaxKind.ModuloExpression =>
                "compute the value before the call and pass it as a parameter",
            SyntaxKind.CoalesceExpression =>
                "'??' binds looser than a comparison: write '(a ?? b) == value'",
            SyntaxKind.EqualsExpression
            or SyntaxKind.NotEqualsExpression
            or SyntaxKind.LessThanExpression
            or SyntaxKind.LessThanOrEqualExpression
            or SyntaxKind.GreaterThanExpression
            or SyntaxKind.GreaterThanOrEqualExpression =>
                "a comparison is no operand of another; join conditions with '&&', '||' or '!'",
            _ => null,
        };
}
