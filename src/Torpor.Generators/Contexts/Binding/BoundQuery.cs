using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A query method and what it becomes. A method with <see cref="Refusals"/> has no
/// <see cref="Plan"/> and is implemented with a body that throws.
/// </summary>
internal sealed record BoundQuery(
    QueryMethod Method,
    SignatureQuery? Plan,
    IReadOnlyList<ContextDiagnostic> Refusals
);
