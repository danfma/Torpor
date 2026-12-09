using System.Linq;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Pipeline;

/// <summary>
/// A value-equal diagnostic. Mapping and projection outputs retain a source span located through
/// the compilation. Context outputs instead retain a tree anchor, so pragma suppression works
/// without combining their outputs with the compilation.
/// </summary>
internal sealed record PipelineDiagnostic
{
    /// <summary>Custom tag of a rule whose diagnostics are reported but never reject a mapping.</summary>
    public const string NonBlockingTag = "NonBlocking";

    private PipelineDiagnostic(
        DiagnosticDescriptor descriptor,
        SourceSpan? span,
        SourceAnchor? anchor,
        EquatableArray<string> arguments
    )
    {
        Descriptor = descriptor;
        Span = span;
        Anchor = anchor;
        Arguments = arguments;
    }

    public DiagnosticDescriptor Descriptor { get; }

    public SourceSpan? Span { get; }

    public SourceAnchor? Anchor { get; }

    public EquatableArray<string> Arguments { get; }

    /// <summary>Whether the rule rejects its mapping; a rule opts out with <see cref="NonBlockingTag"/>.</summary>
    public bool IsBlocking => !Descriptor.CustomTags.Contains(NonBlockingTag);

    public Diagnostic ToDiagnostic(SourceLocator locator) =>
        Diagnostic.Create(
            Descriptor,
            Anchor?.Location ?? locator.LocationOf(Span!),
            [.. Arguments]
        );

    public Diagnostic ToDiagnostic() =>
        Anchor is { } anchor
            ? Diagnostic.Create(Descriptor, anchor.Location, [.. Arguments])
            : throw new System.InvalidOperationException(
                "A span diagnostic requires a SourceLocator."
            );

    /// <summary>Relocates a projection finding to the context method's return type.</summary>
    public PipelineDiagnostic At(SourceAnchor anchor) => Of(Descriptor, anchor, [.. Arguments]);

    public static PipelineDiagnostic Of(
        DiagnosticDescriptor descriptor,
        SourceAnchor anchor,
        params string[] arguments
    ) =>
        new(
            descriptor,
            null,
            anchor ?? throw new System.ArgumentNullException(nameof(anchor)),
            EquatableArray.From(arguments)
        );

    public static PipelineDiagnostic OfSpan(
        DiagnosticDescriptor descriptor,
        SourceSpan? span,
        EquatableArray<string> arguments
    ) =>
        new(
            descriptor,
            span ?? throw new System.ArgumentNullException(nameof(span)),
            null,
            arguments
        );
}
