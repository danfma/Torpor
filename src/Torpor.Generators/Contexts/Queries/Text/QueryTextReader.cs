using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// Reads the text of <c>[Query]</c>, a C# query expression, into the query model (ADR-0023,
/// Decision 8). The grammar is C#'s own, parsed by Roslyn; only the clauses the model has are
/// read, and the first syntax error or unsupported construct stops the reading. The text may be
/// half typed: it never throws.
/// </summary>
internal static class QueryTextReader
{
    public static QueryReading Read(string text)
    {
        if (SyntaxFactory.ParseTokens(text).First().Text != "from")
        {
            return new QueryReading(null, null);
        }

        var expression = SyntaxFactory.ParseExpression(text, consumeFullText: false);

        if (SyntaxErrors.FirstOf(text, expression) is { } error)
        {
            return new QueryReading(null, error);
        }

        if (expression is not QueryExpressionSyntax query)
        {
            return new QueryReading(null, null);
        }

        if (SyntaxErrors.TextAfter(text, expression) is { } trailing)
        {
            return new QueryReading(null, trailing);
        }

        return ReadQuery(query);
    }

    private static QueryReading ReadQuery(QueryExpressionSyntax query)
    {
        var from = query.FromClause;

        if (from.Type is { } type)
        {
            return Refused(
                UnsupportedConstructs.Of(
                    type,
                    "a typed range variable",
                    $"write 'from {from.Identifier.Text} in {from.Expression}'"
                )
            );
        }

        var variable = NameOf(from.Identifier);
        var conditions = new ConditionReader(variable.Text);
        var filters = new List<QueryCondition>();
        var orderings = new List<QueryOrdering>();
        var ordered = false;

        foreach (var clause in query.Body.Clauses)
        {
            if (clause is WhereClauseSyntax where)
            {
                if (conditions.Condition(where.Condition) is not { } condition)
                {
                    return Refused(conditions.Refusal!);
                }

                filters.Add(condition);
            }
            else if (clause is OrderByClauseSyntax orderBy && !ordered)
            {
                ordered = true;

                foreach (var ordering in orderBy.Orderings)
                {
                    if (conditions.Ordering(ordering) is not { } key)
                    {
                        return Refused(conditions.Refusal!);
                    }

                    orderings.Add(key);
                }
            }
            else
            {
                return Refused(UnsupportedConstructs.Of(clause));
            }
        }

        if (UnsupportedConstructs.Ending(query.Body, variable.Text) is { } ending)
        {
            return Refused(ending);
        }

        var source = new QueryName(from.Expression.ToString(), RangeOf(from.Expression));

        return new QueryReading(
            new QueryModel(
                variable,
                source,
                EquatableArray.From(filters),
                EquatableArray.From(orderings)
            ),
            null
        );
    }

    internal static TextRange RangeOf(SyntaxNode node) => new(node.SpanStart, node.Span.Length);

    internal static TextRange RangeOf(SyntaxToken token) => new(token.SpanStart, token.Span.Length);

    internal static QueryName NameOf(SyntaxToken token) => new(token.ValueText, RangeOf(token));

    private static QueryReading Refused(QueryFinding finding) => new(null, finding);
}
