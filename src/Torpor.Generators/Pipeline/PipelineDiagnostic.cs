using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// A diagnostic without Roslyn objects (no <see cref="Location"/>, no syntax), so it can travel
/// through the cached pipeline and still compare by value.
/// </summary>
internal sealed record PipelineDiagnostic(
    DiagnosticDescriptor Descriptor,
    SourceSpan? Span,
    EquatableArray<string> Arguments
)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Span?.ToLocation(), [.. Arguments]);
}

/// <summary>
/// File and span of a node or token. <see cref="Location.Create(string, TextSpan, LinePositionSpan)"/>
/// makes an external-file location: the build reports file and line without keeping the syntax tree.
/// </summary>
internal sealed record SourceSpan(string FilePath, TextSpan Span, LinePositionSpan LineSpan)
{
    public Location ToLocation() => Location.Create(FilePath, Span, LineSpan);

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
