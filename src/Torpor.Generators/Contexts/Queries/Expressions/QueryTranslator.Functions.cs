using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Contexts.Queries.Expressions;

/// <summary>
/// Function calls in <c>[Query]</c> (design spike), in both styles side by side, so they can be
/// compared: C# members (<c>o.Name.ToLower()</c>, <c>o.Name.StartsWith(prefix)</c>,
/// <c>(o.Notes ?? fallback)</c>) and decoupled SQL names (<c>lower(o.Name)</c>,
/// <c>coalesce(o.Notes, fallback)</c>, <c>like(o.Name, pattern)</c>, <c>starts_with(o.Name, prefix)</c>,
/// and functions declared with <c>[SqlFunction]</c>). Both translate to the same criteria calls.
/// </summary>
internal sealed partial class QueryTranslator
{
    private const string Functions = "global::Torpor.Sessions.Queries.Criteria.SqlFunctions";
    private const string Text = "string";

    private const string SupportedCalls =
        "o.Member.ToLower(), o.Member.StartsWith(p), (o.Member ?? p), lower(x), coalesce(x, p), like(x, p), starts_with(x, p) and functions declared with [SqlFunction]";

    private static readonly string[] BuiltIns = ["lower", "coalesce", "like", "starts_with"];

    private static bool IsComputed(ExpressionSyntax expression) =>
        Unwrapped(expression) is InvocationExpressionSyntax
        || Unwrapped(expression).IsKind(SyntaxKind.CoalesceExpression);

    /// <summary><c>computed == parameter</c>, either way round; only equality is supported.</summary>
    private string ComputedComparison(BinaryExpressionSyntax comparison)
    {
        if (!comparison.IsKind(SyntaxKind.EqualsExpression))
        {
            throw Unsupported(
                comparison.OperatorToken,
                $"'{comparison.OperatorToken}' on a function result",
                "; only == is supported"
            );
        }

        var leftIsComputed = IsComputed(comparison.Left);
        var computed = Computed(leftIsComputed ? comparison.Left : comparison.Right);
        var argument = TextParameter(
            leftIsComputed ? comparison.Right : comparison.Left,
            "the compared value"
        );

        return $"{computed}.Eq({argument})";
    }

    /// <summary>A text value computed from a member: <c>ComputedText</c> C#.</summary>
    private string Computed(ExpressionSyntax expression)
    {
        var unwrapped = Unwrapped(expression);

        if (
            unwrapped is BinaryExpressionSyntax coalesce
            && coalesce.IsKind(SyntaxKind.CoalesceExpression)
        )
        {
            return $"{Functions}.Coalesce({TextColumn(coalesce.Left)}, {TextParameter(coalesce.Right, "the ?? fallback")})";
        }

        var invocation = (InvocationExpressionSyntax)unwrapped;
        var arguments = invocation
            .ArgumentList.Arguments.Select(argument => argument.Expression)
            .ToList();

        if (
            invocation.Expression
                is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ToLower" } member
            && arguments.Count == 0
        )
        {
            return $"{Functions}.Lower({TextColumn(member.Expression)})";
        }

        if (invocation.Expression is not IdentifierNameSyntax function)
        {
            throw Refused(invocation);
        }

        var name = function.Identifier.ValueText;

        switch (name)
        {
            case "lower":
                Arity(function, arguments.Count, 1, "text");

                return $"{Functions}.Lower({TextColumn(arguments[0])})";
            case "coalesce":
                Arity(function, arguments.Count, 2, "text, text");

                return $"{Functions}.Coalesce({TextColumn(arguments[0])}, {TextParameter(arguments[1], "argument 2 of coalesce")})";
            case "like" or "starts_with":
                throw Unsupported(
                    function,
                    $"'{name}' as a value",
                    "; it is a condition: use it alone, not in a comparison"
                );
        }

        var declared = Declared(function);
        Arity(
            function,
            arguments.Count,
            declared.Parameters.Count,
            string.Join(", ", declared.Parameters)
        );

        if (declared.Returns != Text || declared.Parameters.Any(parameter => parameter != Text))
        {
            throw Unsupported(
                function,
                $"the declared function '{name}' with non-text types",
                "; the spike runs text functions only"
            );
        }

        return $"{Functions}.Call(\"{name}\", {TextColumn(arguments[0])})";
    }

    /// <summary>A function call used as a condition: <c>o.Name.StartsWith(p)</c>, <c>like(x, p)</c>, <c>starts_with(x, p)</c>.</summary>
    private string Predicate(InvocationExpressionSyntax invocation)
    {
        var arguments = invocation
            .ArgumentList.Arguments.Select(argument => argument.Expression)
            .ToList();

        if (
            invocation.Expression
                is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "StartsWith" } member
            && arguments.Count == 1
            && IsMemberPath(member.Expression)
        )
        {
            return $"{Functions}.StartsWith({TextColumn(member.Expression)}, {TextParameter(arguments[0], "the prefix")})";
        }

        if (invocation.Expression is not IdentifierNameSyntax function)
        {
            throw Refused(invocation);
        }

        var name = function.Identifier.ValueText;

        switch (name)
        {
            case "like":
                Arity(function, arguments.Count, 2, "text, text");

                return $"{TextColumn(arguments[0])}.Like({TextParameter(arguments[1], "the pattern")})";
            case "starts_with":
                Arity(function, arguments.Count, 2, "text, text");

                return $"{Functions}.StartsWith({TextColumn(arguments[0])}, {TextParameter(arguments[1], "the prefix")})";
        }

        Declared(function);

        throw Unsupported(
            function,
            $"'{name}(…)' as a condition",
            "; it returns a value: compare it with a parameter"
        );
    }

    private DeclaredFunction Declared(IdentifierNameSyntax function)
    {
        var name = function.Identifier.ValueText;

        return _functions.FirstOrDefault(declared => declared.Name == name)
            ?? throw Problem(
                ContextDiagnostics.QueryUnknownFunction,
                function,
                name,
                string.Join(
                    ", ",
                    BuiltIns.Concat(_functions.Select(declared => declared.Name + " (declared)"))
                )
            );
    }

    private static void Arity(IdentifierNameSyntax function, int given, int expected, string types)
    {
        if (given != expected)
        {
            throw Problem(
                ContextDiagnostics.QueryFunctionArity,
                function,
                function.Identifier.ValueText,
                expected.ToString(System.Globalization.CultureInfo.InvariantCulture),
                types,
                given.ToString(System.Globalization.CultureInfo.InvariantCulture)
            );
        }
    }

    /// <summary>The C# of a text column of the range variable, for a function argument.</summary>
    private string TextColumn(ExpressionSyntax expression)
    {
        if (!IsMemberPath(expression))
        {
            throw Refused(expression);
        }

        var column = Column(expression);

        return column.ValueType == Text
            ? $"{_entity.ColumnsType}.{column.CriteriaName}"
            : throw Unsupported(
                expression,
                $"'{expression}' ({column.ValueType.Replace("global::", "")}) as a text function argument",
                "; only string members are supported"
            );
    }

    /// <summary>A string method parameter, by bare name; <c>default</c> keeps the translation going after a problem.</summary>
    private string TextParameter(ExpressionSyntax expression, string role)
    {
        var parameter = Parameter(expression);

        if (parameter is null)
        {
            return "default!";
        }

        if (parameter.Type != Text)
        {
            _problems.Add(
                new QueryProblem(
                    ContextDiagnostics.ParameterTypeMismatch,
                    expression.SpanStart,
                    expression.Span.Length,
                    [parameter.Name, parameter.Display, role, Text]
                )
            );
        }

        return "@" + parameter.Name;
    }

    private static ExpressionSyntax Unwrapped(ExpressionSyntax expression) =>
        expression is ParenthesizedExpressionSyntax parenthesized
            ? Unwrapped(parenthesized.Expression)
            : expression;
}
