using System.Collections.Generic;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// What binding a context gives: the context to emit, or <see langword="null"/> when the class
/// cannot be one, and everything the rules found, in the order they are reported.
/// </summary>
internal sealed record ContextBinding(
    BoundContext? Context,
    IReadOnlyList<PipelineDiagnostic> Diagnostics
);
