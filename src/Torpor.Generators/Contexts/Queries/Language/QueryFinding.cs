using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>A diagnostic at a position of the query's text, which its source places in a file.</summary>
internal sealed record QueryFinding(
    DiagnosticDescriptor Descriptor,
    TextRange Range,
    EquatableArray<string> Arguments
)
{
    public static QueryFinding Of(
        DiagnosticDescriptor descriptor,
        TextRange range,
        params string[] arguments
    ) => new(descriptor, range, EquatableArray.From(arguments));

    public PipelineDiagnostic At(SourceTextMap map) =>
        PipelineDiagnostic.Of(
            Descriptor,
            map.AnchorOf(Range.Start, Range.Length),
            Arguments.ToArray()
        );
}
