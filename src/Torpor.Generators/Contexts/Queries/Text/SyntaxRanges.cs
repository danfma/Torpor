using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>Where Roslyn's nodes and tokens of a query's text are, as the model keeps positions.</summary>
internal static class SyntaxRanges
{
    public static TextRange RangeOf(SyntaxNode node) => new(node.SpanStart, node.Span.Length);

    public static TextRange RangeOf(SyntaxToken token) => new(token.SpanStart, token.Span.Length);

    public static QueryName NameOf(SyntaxToken token) => new(token.ValueText, RangeOf(token));
}
