using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A diagnostic of a context as the pipeline carries it: its rule, where it is reported and the
/// arguments of its message. It compares by value, so an unchanged diagnostic is not reported again.
/// </summary>
internal sealed record ContextDiagnostic(
    DiagnosticDescriptor Descriptor,
    SourceAnchor Anchor,
    EquatableArray<string> Arguments
)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Anchor.Location, [.. Arguments]);
}
