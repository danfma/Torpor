using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// A diagnostic without Roslyn objects (no <see cref="Location"/>, no syntax), so it can travel
/// through the cached pipeline and still compare by value. A blocking diagnostic rejects the
/// mapping it belongs to; a non-blocking one is only reported, and the mapping still generates.
/// </summary>
internal sealed record PipelineDiagnostic(
    DiagnosticDescriptor Descriptor,
    SourceSpan? Span,
    EquatableArray<string> Arguments
)
{
    /// <summary>Custom tag of a rule whose diagnostics are reported but never reject a mapping.</summary>
    public const string NonBlockingTag = "NonBlocking";

    /// <summary>Whether the rule rejects its mapping; a rule opts out with <see cref="NonBlockingTag"/>.</summary>
    public bool IsBlocking => !Descriptor.CustomTags.Contains(NonBlockingTag);

    public Diagnostic ToDiagnostic(SourceLocator locator) =>
        Diagnostic.Create(
            Descriptor,
            Span is { } span ? locator.LocationOf(span) : null,
            [.. Arguments]
        );
}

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
