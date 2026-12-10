using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>The facts needed to emit query implementations for a shape-refused repository.</summary>
internal sealed record RefusedRepository(
    string Name,
    bool IsRecord,
    EquatableArray<QueryMethod> Methods,
    string ShapeProblem
);
