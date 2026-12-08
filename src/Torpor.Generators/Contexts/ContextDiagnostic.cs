using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A diagnostic of a context as the pipeline carries it: its rule, where it is reported and the
/// arguments of its message. It compares by value except for its <see cref="Anchor"/>, which is
/// equal only for the same syntax tree instance: an unchanged diagnostic in an unedited file is
/// not reported again, and one in an edited file is, in the new tree.
/// </summary>
internal sealed record ContextDiagnostic(
    DiagnosticDescriptor Descriptor,
    SourceAnchor Anchor,
    EquatableArray<string> Arguments
)
{
    public Diagnostic ToDiagnostic() =>
        Diagnostic.Create(Descriptor, Anchor.Location, [.. Arguments]);

    public static ContextDiagnostic Of(
        DiagnosticDescriptor descriptor,
        SourceAnchor anchor,
        params string[] arguments
    ) => new(descriptor, anchor, EquatableArray.From(arguments));
}
