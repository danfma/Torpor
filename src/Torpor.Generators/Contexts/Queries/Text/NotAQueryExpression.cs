using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// The text is no query expression at all. What to write instead names the repository, which the
/// reader does not know: the kind that does says so before the binder sees the reading.
/// </summary>
internal sealed record NotAQueryExpression : QueryReading
{
    public static QueryReading RefusalNaming(string repository) =>
        new RefusedQuery(
            QueryFinding.Of(
                ContextDiagnostics.QuerySyntaxError,
                new TextRange(0, 0),
                $"the text is not a query expression; write 'from o in {repository} where … select o'"
            )
        );
}
