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

    private const string TakeAPage =
        "; a query takes no paging in its text: give the method a Page parameter";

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
            : HintFor(token.Text) is { Length: > 0 } own ? own
            : HintBefore(text, token);

        var range =
            span.Length > 0 ? new TextRange(span.Start, span.Length) : SyntaxRanges.RangeOf(token);

        return Finding(
            range,
            $"{error.Id}: {error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)}{hint}"
        );
    }

    /// <summary>
    /// A directive is refused: the text is parsed without the project's symbols, so an
    /// <c>#if</c> around a clause would drop it and read every row.
    /// </summary>
    public static QueryFinding? DirectiveIn(string text)
    {
        var trivia = TokensAndEndOf(text)
            .SelectMany(token => token.LeadingTrivia.Concat(token.TrailingTrivia))
            .FirstOrDefault(trivia =>
                trivia.IsDirective || trivia.IsKind(SyntaxKind.DisabledTextTrivia)
            );

        return trivia.IsKind(SyntaxKind.None)
            ? null
            : Finding(
                new TextRange(trivia.SpanStart, trivia.Span.Length),
                "a preprocessor directive is not part of a query, and one could drop a filter; remove it"
            );
    }

    /// <summary><c>(from …).Take(5)</c>, as LINQ's method syntax would page a query.</summary>
    public static QueryFinding? PagingAround(string text)
    {
        var tokens = TokensOf(text).ToList();

        var call = tokens
            .Skip(1)
            .Where(
                (token, index) =>
                    token.Text is "Skip" or "Take" && tokens[index].IsKind(SyntaxKind.DotToken)
            )
            .FirstOrDefault();

        return call.Text is null or ""
            ? null
            : Finding(SyntaxRanges.RangeOf(call), $"'{call.Text}' pages a query{TakeAPage}");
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
            SyntaxRanges.RangeOf(token),
            $"'{token.Text}' follows the end of the query; remove it, or join it to the condition with '&&' or '||'{HintFor(token.Text)}"
        );
    }

    /// <summary>Roslyn reads <c>NOT</c> as a name and stops at what follows it.</summary>
    private static string HintBefore(string text, SyntaxToken stoppedAt)
    {
        var before = TokensOf(text).LastOrDefault(token => token.SpanStart < stoppedAt.SpanStart);

        return before.Text is "NOT" or "not" ? HintFor(before.Text) : "";
    }

    /// <summary>The token that holds or follows a position; the last one when none does.</summary>
    private static SyntaxToken TokenAt(string text, int position)
    {
        var tokens = TokensOf(text).ToList();
        var at = tokens.FindIndex(token => token.Span.End > position);

        return tokens[at < 0 ? tokens.Count - 1 : at];
    }

    private static IEnumerable<SyntaxToken> TokensOf(string text) =>
        TokensAndEndOf(text).Where(token => token.Text.Length > 0);

    /// <summary>The tokens with the one that ends the text, which holds the trivia after the last.</summary>
    private static IEnumerable<SyntaxToken> TokensAndEndOf(string text) =>
        SyntaxFactory.ParseTokens(text);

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
            "skip" or "take" or "limit" or "offset" or "LIMIT" or "OFFSET" => TakeAPage,
            _ => "",
        };

    private static QueryFinding Finding(TextRange range, string message) =>
        QueryFinding.Of(ContextDiagnostics.QuerySyntaxError, range, message);
}
