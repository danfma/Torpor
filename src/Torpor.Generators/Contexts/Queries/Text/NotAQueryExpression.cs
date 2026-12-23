using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// The refusal of a text that is no query expression at all. What to write instead names the
/// repository, which the reader does not know: the kind that does asks for it.
/// </summary>
internal static class NotAQueryExpression
{
    public static RefusedQuery RefusalNaming(string repository) =>
        new(
            QueryFinding.Of(
                ContextDiagnostics.QuerySyntaxError,
                new TextRange(0, 0),
                $"the text is not a query expression; write 'from o in {repository} where … select o'"
            )
        );
}
