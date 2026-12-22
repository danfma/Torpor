using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// TORP0089: Roslyn's own id and message on the token it stopped at, with what to write for the
/// spellings of SQL, and the text left over after the query, which Roslyn does not place.
/// </summary>
internal static class SyntaxErrors
{
    private const string TooManyCharacters = "CS1012";

    public static QueryFinding? FirstOf(string text, ExpressionSyntax expression)
    {
        var error = expression
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)
            .FirstOrDefault();

        if (error is null)
        {
            return null;
        }

        var span = error.Location.SourceSpan;
        var token = TokenAt(text, span.Start);

        var hint =
            error.Id == TooManyCharacters
                ? "; write a string argument with double quotes, \"day\", not 'day'"
                : HintFor(token.Text);

        var range =
            span.Length > 0
                ? new TextRange(span.Start, span.Length)
                : QueryTextReader.RangeOf(token);

        return Finding(
            range,
            $"{error.Id}: {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}{hint}"
        );
    }

    /// <summary>A comment after the query is not text left over; a token is.</summary>
    public static QueryFinding? TextAfter(string text, ExpressionSyntax expression)
    {
        var token = TokensOf(text).FirstOrDefault(token => token.SpanStart >= expression.Span.End);

        if (token.Text is null or "")
        {
            return null;
        }

        return Finding(
            QueryTextReader.RangeOf(token),
            $"'{token.Text}' follows the end of the query; remove it, or join it to the condition with '&&' or '||'{HintFor(token.Text)}"
        );
    }

    /// <summary>The token that holds or follows a position; the last one when none does.</summary>
    private static SyntaxToken TokenAt(string text, int position)
    {
        var tokens = TokensOf(text).ToList();
        var at = tokens.FindIndex(token => token.Span.End > position);

        return tokens[at < 0 ? tokens.Count - 1 : at];
    }

    private static IEnumerable<SyntaxToken> TokensOf(string text) =>
        SyntaxFactory.ParseTokens(text).Where(token => token.Text.Length > 0);

    private static string HintFor(string token) =>
        token switch
        {
            "AND" or "and" => "; write '&&' instead of 'AND'",
            "OR" or "or" => "; write '||' instead of 'OR'",
            "NOT" or "not" => "; write '!' instead of 'NOT'",
            "IS" => "; write '== null' or '!= null'",
            "LIKE" or "like" => "; write the pattern match in [Sql]",
            "desc" or "DESC" => "; write 'descending'",
            "asc" or "ASC" => "; write 'ascending'",
            "order" => "; write 'orderby' as one word",
            _ => "",
        };

    private static QueryFinding Finding(TextRange range, string message) =>
        QueryFinding.Of(ContextDiagnostics.QuerySyntaxError, range, message);
}
