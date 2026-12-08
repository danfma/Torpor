using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using EquatableArrayOfFunctions = Torpor.Generators.Pipeline.EquatableArray<Torpor.Generators.Contexts.DeclaredFunction>;

namespace Torpor.Generators.Contexts.Queries.Expressions;

/// <summary>
/// Translates a C# query expression held in a string into a <see cref="CriteriaPlan"/>. Roslyn
/// parses it (<see cref="SyntaxFactory.ParseExpression(string, int, ParseOptions, bool)"/>); this
/// class only binds the tree by hand against the mapping metadata: the range source is a repository
/// property of the context, member paths go through the range variable, every other identifier is a
/// method parameter by its bare name. Whatever criteria cannot run is refused, naming the clause.
/// </summary>
internal sealed partial class QueryTranslator
{
    private const string Restrictions = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    private readonly ContextEntity _entity;
    private readonly string _range;
    private readonly RepositoryMethod _method;
    private readonly HashSet<string> _used = [];
    private readonly List<QueryProblem> _problems;
    private readonly EquatableArrayOfFunctions _functions;

    private QueryTranslator(
        ContextEntity entity,
        string range,
        RepositoryMethod method,
        List<QueryProblem> problems,
        EquatableArrayOfFunctions functions
    )
    {
        _entity = entity;
        _range = range;
        _method = method;
        _problems = problems;
        _functions = functions;
    }

    /// <summary>Parses and translates; a syntax error or an unsupported clause stops the translation.</summary>
    public static CriteriaPlan? Translate(
        RepositoryMethod method,
        string contextName,
        IReadOnlyDictionary<string, ContextEntity> sources,
        EquatableArrayOfFunctions functions,
        List<QueryProblem> problems
    )
    {
        try
        {
            var query = Parse(method.Query ?? "");
            var from = query.FromClause;

            if (from.Type is not null)
            {
                throw Unsupported(from.Type, "a typed range variable", "");
            }

            if (
                from.Expression is not IdentifierNameSyntax source
                || !sources.TryGetValue(source.Identifier.ValueText, out var entity)
            )
            {
                throw Problem(
                    ContextDiagnostics.QueryUnknownSource,
                    from.Expression,
                    from.Expression.ToString(),
                    contextName,
                    string.Join(", ", sources.Keys)
                );
            }

            var translator = new QueryTranslator(
                entity,
                from.Identifier.ValueText,
                method,
                problems,
                functions
            );

            return translator.Body(query.Body);
        }
        catch (QueryProblemException failure)
        {
            problems.Add(failure.Problem);

            return null;
        }
    }

    /// <summary>The query expression, or the first syntax error Roslyn reports in it.</summary>
    private static QueryExpressionSyntax Parse(string text)
    {
        var expression = SyntaxFactory.ParseExpression(text);

        var error = expression
            .GetDiagnostics()
            .FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        if (error is not null)
        {
            var span = error.Location.SourceSpan;

            throw new QueryProblemException(
                new QueryProblem(
                    ContextDiagnostics.QuerySyntax,
                    span.Start,
                    span.Length,
                    [
                        $"{error.Id}: {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}",
                    ]
                )
            );
        }

        return expression as QueryExpressionSyntax
            ?? throw Problem(
                ContextDiagnostics.QuerySyntax,
                expression,
                "expected a query expression: from o in Orders … select o"
            );
    }

    private CriteriaPlan Body(QueryBodySyntax body)
    {
        var conditions = new List<string>();
        var orderings = new List<string>();

        foreach (var clause in body.Clauses)
        {
            switch (clause)
            {
                case WhereClauseSyntax filter:
                    conditions.Add(Condition(filter.Condition));
                    break;
                case OrderByClauseSyntax orderBy:
                    orderings.AddRange(orderBy.Orderings.Select(Ordering));
                    break;
                case JoinClauseSyntax join:
                    throw Unsupported(
                        join.JoinKeyword,
                        "'join'",
                        "; the criteria runtime has no joins"
                    );
                case LetClauseSyntax let:
                    throw Unsupported(let.LetKeyword, "'let'", "");
                case FromClauseSyntax from:
                    throw Unsupported(from.FromKeyword, "a second 'from'", "");
                default:
                    throw Unsupported(clause, $"the clause '{clause}'", "");
            }
        }

        if (body.SelectOrGroup is GroupClauseSyntax group)
        {
            throw Unsupported(
                group.GroupKeyword,
                "'group'",
                "; the criteria runtime has no aggregates"
            );
        }

        if (body.Continuation is { } continuation)
        {
            throw Unsupported(continuation.IntoKeyword, "'into'", "");
        }

        var select = (SelectClauseSyntax)body.SelectOrGroup;

        if (
            select.Expression is not IdentifierNameSyntax selected
            || selected.Identifier.ValueText != _range
        )
        {
            throw Unsupported(
                select.Expression,
                $"the projection 'select {select.Expression}'",
                $"; select the range variable ('select {_range}')"
            );
        }

        var where = conditions.Count switch
        {
            0 => null,
            1 => conditions[0],
            _ => $"{Restrictions}.And({string.Join(", ", conditions)})",
        };

        return new CriteriaPlan(_entity, where, orderings, _used);
    }

    private string Condition(ExpressionSyntax expression) =>
        expression switch
        {
            ParenthesizedExpressionSyntax parenthesized => Condition(parenthesized.Expression),
            PrefixUnaryExpressionSyntax prefix
                when prefix.IsKind(SyntaxKind.LogicalNotExpression) =>
                $"{Restrictions}.Not({Condition(prefix.Operand)})",
            BinaryExpressionSyntax logical when logical.IsKind(SyntaxKind.LogicalAndExpression) =>
                $"{Restrictions}.And({Condition(logical.Left)}, {Condition(logical.Right)})",
            BinaryExpressionSyntax logical when logical.IsKind(SyntaxKind.LogicalOrExpression) =>
                $"{Restrictions}.Or({Condition(logical.Left)}, {Condition(logical.Right)})",
            BinaryExpressionSyntax comparison
                when ComparisonOf(comparison.Kind()) is not null
                    && (IsComputed(comparison.Left) || IsComputed(comparison.Right)) =>
                ComputedComparison(comparison),
            BinaryExpressionSyntax comparison when ComparisonOf(comparison.Kind()) is not null =>
                Comparison(comparison),
            InvocationExpressionSyntax invocation => Predicate(invocation),
            _ => throw Refused(expression),
        };

    /// <summary>
    /// <c>member op parameter</c>, <c>parameter op member</c> (the operator is mirrored), or
    /// <c>member == null</c> / <c>member != null</c>.
    /// </summary>
    private string Comparison(BinaryExpressionSyntax comparison)
    {
        var kind = comparison.Kind();
        var leftIsMember = IsMemberPath(comparison.Left);
        var member = leftIsMember ? comparison.Left : comparison.Right;
        var value = leftIsMember ? comparison.Right : comparison.Left;

        if (!IsMemberPath(member))
        {
            throw Problem(
                ContextDiagnostics.QuerySyntax,
                comparison,
                $"'{comparison}' must compare a member of '{_range}' with a parameter"
            );
        }

        var column = Column(member);

        if (value.IsKind(SyntaxKind.NullLiteralExpression))
        {
            return kind switch
            {
                SyntaxKind.EqualsExpression => ColumnComparison.Criterion(
                    _entity,
                    column,
                    "IsNull",
                    ""
                ),
                SyntaxKind.NotEqualsExpression => ColumnComparison.Criterion(
                    _entity,
                    column,
                    "IsNotNull",
                    ""
                ),
                _ => throw Problem(
                    ContextDiagnostics.QuerySyntax,
                    comparison,
                    "null compares only with == and !="
                ),
            };
        }

        var parameter = Parameter(value);
        var method = ComparisonOf(leftIsMember ? kind : Mirror(kind))!;

        if (parameter is null)
        {
            return "";
        }

        if (
            ColumnComparison.TypeProblem(
                _entity,
                column,
                parameter,
                value.SpanStart,
                value.Span.Length
            ) is
            { } problem
        )
        {
            _problems.Add(problem);
        }

        return ColumnComparison.Criterion(_entity, column, method, "@" + parameter.Name);
    }

    /// <summary>A bare identifier that names a method parameter; anything else is refused.</summary>
    private MethodParameter? Parameter(ExpressionSyntax value)
    {
        if (value is LiteralExpressionSyntax)
        {
            throw Refused(value);
        }

        if (value is not IdentifierNameSyntax identifier)
        {
            throw Refused(value);
        }

        var name = identifier.Identifier.ValueText;
        var parameter = _method.Parameters.FirstOrDefault(candidate =>
            candidate.Name == name && !candidate.IsCancellationToken
        );

        if (parameter is null)
        {
            // Reported, and the translation goes on, so the query's other problems show too.
            _problems.Add(
                new QueryProblem(
                    ContextDiagnostics.QueryUnknownIdentifier,
                    identifier.SpanStart,
                    identifier.Span.Length,
                    [name, _range, _method.Name]
                )
            );

            return null;
        }

        _used.Add(name);

        return parameter;
    }

    private string Ordering(OrderingSyntax ordering) =>
        ColumnComparison.Criterion(
            _entity,
            Column(ordering.Expression),
            ordering.AscendingOrDescendingKeyword.IsKind(SyntaxKind.DescendingKeyword)
                ? "Desc"
                : "Asc",
            ""
        );

    /// <summary>The column of <c>o.Status</c> or <c>o.Total.Amount</c>; the path must start at the range variable.</summary>
    private ContextColumn Column(ExpressionSyntax expression)
    {
        var segments = new List<string>();
        var current = expression;

        while (
            current is MemberAccessExpressionSyntax access
            && access.IsKind(SyntaxKind.SimpleMemberAccessExpression)
        )
        {
            segments.Insert(0, access.Name.Identifier.ValueText);
            current = access.Expression;
        }

        if (current is not IdentifierNameSyntax root || segments.Count == 0)
        {
            throw Refused(expression);
        }

        if (root.Identifier.ValueText != _range)
        {
            throw Problem(
                ContextDiagnostics.QueryUnknownIdentifier,
                root,
                root.Identifier.ValueText,
                _range,
                _method.Name
            );
        }

        return ColumnComparison.Resolve(
            _entity,
            string.Join(".", segments),
            "Query",
            expression.SpanStart,
            expression.Span.Length
        );
    }

    private bool IsMemberPath(ExpressionSyntax expression)
    {
        var current = expression;

        while (current is MemberAccessExpressionSyntax access)
        {
            current = access.Expression;
        }

        return current != expression
            && current is IdentifierNameSyntax root
            && root.Identifier.ValueText == _range;
    }

    /// <summary>A construct C# allows but the subset refuses, named by what it is.</summary>
    private static QueryProblemException Refused(ExpressionSyntax expression) =>
        expression switch
        {
            InvocationExpressionSyntax => Unsupported(
                expression,
                $"the method call '{expression}'",
                $"; [Query] supports {SupportedCalls}; use [Sql] for anything else"
            ),
            LiteralExpressionSyntax => Unsupported(
                expression,
                $"the literal {expression}",
                "; pass it as a method parameter"
            ),
            _ => Unsupported(expression, $"the expression '{expression}'", ""),
        };

    private static string? ComparisonOf(SyntaxKind kind) =>
        kind switch
        {
            SyntaxKind.EqualsExpression => "Eq",
            SyntaxKind.NotEqualsExpression => "Ne",
            SyntaxKind.LessThanExpression => "Lt",
            SyntaxKind.LessThanOrEqualExpression => "Le",
            SyntaxKind.GreaterThanExpression => "Gt",
            SyntaxKind.GreaterThanOrEqualExpression => "Ge",
            _ => null,
        };

    private static SyntaxKind Mirror(SyntaxKind kind) =>
        kind switch
        {
            SyntaxKind.LessThanExpression => SyntaxKind.GreaterThanExpression,
            SyntaxKind.LessThanOrEqualExpression => SyntaxKind.GreaterThanOrEqualExpression,
            SyntaxKind.GreaterThanExpression => SyntaxKind.LessThanExpression,
            SyntaxKind.GreaterThanOrEqualExpression => SyntaxKind.LessThanOrEqualExpression,
            _ => kind,
        };

    private static QueryProblemException Unsupported(
        SyntaxNodeOrToken at,
        string construct,
        string hint
    ) =>
        new(
            new QueryProblem(
                ContextDiagnostics.QueryUnsupported,
                at.SpanStart,
                at.Span.Length,
                [construct, hint]
            )
        );

    private static QueryProblemException Problem(
        DiagnosticDescriptor descriptor,
        SyntaxNode at,
        params string[] arguments
    ) => new(new QueryProblem(descriptor, at.SpanStart, at.Span.Length, arguments));
}
