using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// File and span of a node or token, kept instead of the syntax tree so the pipeline model stays
/// cacheable; <see cref="SourceLocator"/> finds the tree again when the diagnostic is reported.
/// </summary>
internal sealed record SourceSpan(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public static SourceSpan? Of(SyntaxNode node) => Of(node.GetLocation());

    /// <summary>The token alone, such as a class identifier, not its whole parent node.</summary>
    public static SourceSpan? Of(SyntaxToken token) => Of(token.GetLocation());

    private static SourceSpan? Of(Location location) =>
        location.SourceTree is null
            ? null
            : new SourceSpan(
                location.SourceTree.FilePath,
                location.SourceSpan,
                location.GetLineSpan().Span
            );
}
