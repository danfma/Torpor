using System.Collections.Generic;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A query method and what it becomes. A method with <see cref="Refusals"/> has no
/// <see cref="Plan"/> and is implemented with a body that throws.
/// </summary>
internal sealed record BoundQuery(
    QueryMethod Method,
    QueryPlan? Plan,
    IReadOnlyList<PipelineDiagnostic> Refusals
);
