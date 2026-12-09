using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// Where a diagnostic of a context is reported: a span of a syntax tree. Two anchors are equal only
/// for the same tree instance, and a tree is immutable and replaced whenever its file is edited, so
/// an anchor the pipeline kept from an earlier run is a span of a tree the compilation still holds.
/// That lets the context's diagnostics be located in the tree, where <c>#pragma warning disable</c>
/// and per-file severities apply, without combining them with the compilation (ADR-0023, Decision
/// 14); a path and a span alone give a location a pragma cannot reach.
/// </summary>
internal sealed record SourceAnchor(SyntaxTree Tree, TextSpan Span)
{
    public Location Location => Location.Create(Tree, Span);

    public static SourceAnchor Of(SyntaxNode node) => new(node.SyntaxTree, node.Span);

    /// <summary>The token alone, such as a class identifier, not its whole parent node.</summary>
    public static SourceAnchor Of(SyntaxToken token) => new(token.SyntaxTree!, token.Span);
}
