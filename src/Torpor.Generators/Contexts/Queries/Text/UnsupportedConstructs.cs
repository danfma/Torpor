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

    public static QueryFinding Of(ExpressionSyntax expression) =>
        expression switch
        {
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
            InvocationExpressionSyntax call => Of(CalledName(call), $"'{call}'", InsteadOf(call)),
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
                "write '.', since SQL already reads null through"
            ),
            _ => Of(expression, $"'{expression}'", null),
        };

    public static QueryFinding Of(SyntaxNode node, string construct, string? instead) =>
        Finding(QueryTextReader.RangeOf(node), construct, instead);

    private static QueryFinding At(SyntaxToken token, string construct, string? instead) =>
        Finding(QueryTextReader.RangeOf(token), construct, instead);

    private static QueryFinding Finding(TextRange range, string construct, string? instead) =>
        QueryFinding.Of(
            ContextDiagnostics.UnsupportedInQuery,
            range,
            construct,
            instead is null ? "" : "; " + instead
        );

    private static SyntaxNode CalledName(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access ? access.Name : call.Expression;

    private static string? InsteadOf(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Equals" }
            ? "write '=='"
            : "compute the value before the call and pass it as a parameter";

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
            SyntaxKind.CoalesceExpression => "test for null with '||' instead",
            _ => null,
        };
}
