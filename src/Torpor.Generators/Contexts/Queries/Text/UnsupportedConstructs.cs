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

    /// <summary>What a query ends with other than one <c>select</c>, or <see langword="null"/>.</summary>
    public static QueryFinding? Ending(QueryBodySyntax body, string variable)
    {
        if (body.SelectOrGroup is GroupClauseSyntax group)
        {
            return At(group.GroupKeyword, "'group'", $"write 'select {variable}'");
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
    /// for the static form of <c>Contains</c>, <c>trim</c> for <c>Trim</c>, and the call without
    /// <c>!</c> where that alone stops it. <c>trim</c> does not mean the same, since SQL's removes
    /// spaces only, and the advice says so.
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

        if (IsStoppedByForgivingAlone(call, variable))
        {
            return $"write '{Suggested(call)}', which takes a 'string' column with no converter and 'string' values that are not nullable";
        }

        return Reads(call, variable)
            ? "a call that reads the row is not translated; write the test in [Sql]"
            : "compute the value before the call and pass it as a parameter";
    }

    /// <summary>
    /// The expression as a query takes it: without any <c>!</c> of C#, and without the parentheses
    /// around the whole.
    /// </summary>
    private static ExpressionSyntax Suggested(ExpressionSyntax expression)
    {
        var forgiving = expression
            .DescendantNodesAndSelf()
            .OfType<PostfixUnaryExpressionSyntax>()
            .Where(node => node.IsKind(SyntaxKind.SuppressNullableWarningExpression));

        return Parentheses.Removed(
            expression.ReplaceNodes(forgiving, (_, rewritten) => rewritten.Operand)
        );
    }

    /// <summary>
    /// Whether nothing but the <c>!</c> of C# stands between a call of a member of a <c>string</c>
    /// and its translation, as far as the text tells. It answers for the plain shapes only: the
    /// member of the row, or its <c>ToLower</c> or <c>ToUpper</c>, given parameters and string
    /// literals. Another call or path is judged by the binder, which may refuse it too. An
    /// <c>orderby</c> key takes no call, and a call that is a condition is compared with nothing,
    /// with or without the <c>!</c>.
    /// </summary>
    private static bool IsStoppedByForgivingAlone(
        InvocationExpressionSyntax call,
        string variable
    ) =>
        !call.Ancestors().OfType<OrderingSyntax>().Any()
        && !IsInComparedCondition(call)
        && call.DescendantNodes()
            .Any(node => node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
        && Suggested(call)
            is InvocationExpressionSyntax
            {
                Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } access
            } plain
        && IsStringMember(access, plain)
        && IsPlainReceiver(access.Expression, variable)
        && plain.ArgumentList.Arguments.All(argument => IsPlainValue(argument, variable));

    /// <summary>
    /// Whether the call is, or is inside, a condition written as an operand of a comparison, as
    /// <c>ToLower</c> is in <c>o.Notes.ToLower().Contains(p) == true</c>.
    /// </summary>
    private static bool IsInComparedCondition(InvocationExpressionSyntax call) =>
        call.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().Any(IsComparedCondition);

    private static bool IsComparedCondition(InvocationExpressionSyntax call)
    {
        var outer = call.Ancestors()
            .FirstOrDefault(node =>
                !node.IsKind(SyntaxKind.ParenthesizedExpression)
                && !node.IsKind(SyntaxKind.SuppressNullableWarningExpression)
            );

        return outer is BinaryExpressionSyntax comparison
            && ConditionReader.OperatorOf(comparison.Kind()) is not null
            && call.Expression is MemberAccessExpressionSyntax access
            && FunctionTable.IsMemberCondition(access.Name.Identifier.ValueText);
    }

    private static bool IsStringMember(
        MemberAccessExpressionSyntax access,
        InvocationExpressionSyntax call
    ) =>
        FunctionTable.IsMember(access.Name.Identifier.ValueText, call.ArgumentList.Arguments.Count);

    /// <summary>A member of the row, in any number of <c>ToLower</c> and <c>ToUpper</c>.</summary>
    private static bool IsPlainReceiver(ExpressionSyntax receiver, string variable)
    {
        var inner = Parentheses.Removed(receiver);

        while (
            inner
                is InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } access
                } call
            && call.ArgumentList.Arguments.Count == 0
            && IsStringMember(access, call)
        )
        {
            inner = Parentheses.Removed(access.Expression);
        }

        return MemberPath.NamesOf(inner) is { Count: > 1 } names && names[0].Text == variable;
    }

    /// <summary>A parameter or a string literal, passed by itself.</summary>
    private static bool IsPlainValue(ArgumentSyntax argument, string variable)
    {
        var value = Parentheses.Removed(argument.Expression);

        return argument.NameColon is null
            && argument.RefKindKeyword.IsKind(SyntaxKind.None)
            && (
                value.IsKind(SyntaxKind.StringLiteralExpression)
                || value is IdentifierNameSyntax name && name.Identifier.ValueText != variable
            );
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
