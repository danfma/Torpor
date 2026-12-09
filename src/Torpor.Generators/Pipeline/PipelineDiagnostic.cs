using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// A value-equal diagnostic. Mapping and projection outputs retain a source span located through
/// the compilation. Context outputs instead retain a tree anchor, so pragma suppression works
/// without combining their outputs with the compilation.
/// </summary>
internal sealed record PipelineDiagnostic(
    DiagnosticDescriptor Descriptor,
    SourceSpan? Span,
    EquatableArray<string> Arguments,
    SourceAnchor? Anchor = null
)
{
    /// <summary>Custom tag of a rule whose diagnostics are reported but never reject a mapping.</summary>
    public const string NonBlockingTag = "NonBlocking";

    /// <summary>Whether the rule rejects its mapping; a rule opts out with <see cref="NonBlockingTag"/>.</summary>
    public bool IsBlocking => !Descriptor.CustomTags.Contains(NonBlockingTag);

    public Diagnostic ToDiagnostic(SourceLocator locator) =>
        Diagnostic.Create(
            Descriptor,
            Anchor?.Location ?? (Span is { } span ? locator.LocationOf(span) : null),
            [.. Arguments]
        );

    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Anchor?.Location, [.. Arguments]);

    /// <summary>Relocates a projection finding to the context method's return type.</summary>
    public PipelineDiagnostic At(SourceAnchor anchor) => this with { Span = null, Anchor = anchor };

    public static PipelineDiagnostic Of(
        DiagnosticDescriptor descriptor,
        SourceAnchor anchor,
        params string[] arguments
    ) => new(descriptor, null, EquatableArray.From(arguments), anchor);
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
