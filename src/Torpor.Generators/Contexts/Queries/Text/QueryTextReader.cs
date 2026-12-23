using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;
using static Torpor.Generators.Contexts.Queries.Text.SyntaxRanges;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// Reads the text of <c>[Query]</c>, a C# query expression, into the query model (ADR-0023,
/// Decision 8). The grammar is C#'s own, parsed by Roslyn; only the clauses the model has are
/// read, and the first syntax error or unsupported construct stops the reading. The text may be
/// half typed: it never throws. A text that is no query expression at all reads as null.
/// </summary>
internal static class QueryTextReader
{
    public static QueryReading? Read(string text)
    {
        if (SyntaxErrors.DirectiveIn(text) is { } directive)
        {
            return new RefusedQuery(directive);
        }

        if (SyntaxFactory.ParseTokens(text).First().Text != "from")
        {
            return SyntaxErrors.PagingAround(text) is { } paging ? new RefusedQuery(paging) : null;
        }

        var expression = SyntaxFactory.ParseExpression(text, consumeFullText: false);

        if (SyntaxErrors.FirstOf(text, expression) is { } error)
        {
            return new RefusedQuery(error);
        }

        if (expression is not QueryExpressionSyntax query)
        {
            return null;
        }

        if (SyntaxErrors.TextAfter(text, expression) is { } trailing)
        {
            return new RefusedQuery(trailing);
        }

        return Clauses(query);
    }

    private static QueryReading Clauses(QueryExpressionSyntax query)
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

        var selections = new SelectionReader(variable.Text);

        var selection = selections.Read(((SelectClauseSyntax)query.Body.SelectOrGroup).Expression);

        if (selections.Refusal is { } refusal)
        {
            return Refused(refusal);
        }

        // The name as C# reads it, which '@' is no part of.
        var written = from.Expression is IdentifierNameSyntax name
            ? name.Identifier.ValueText
            : from.Expression.ToString();

        var source = new QueryName(written, RangeOf(from.Expression));

        return new ReadQuery(
            new QueryModel(
                variable,
                source,
                EquatableArray.From(filters),
                EquatableArray.From(orderings),
                selection
            )
        );
    }

    private static RefusedQuery Refused(QueryFinding finding) => new(finding);
}
