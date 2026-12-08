using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The repository of one aggregate: its class and property names, its entity and its queries.
/// <see cref="DeclaredAccessibility"/> is the accessibility of the part the user declared, or
/// <see langword="null"/> when there is none and the generator decides it.
/// </summary>
internal sealed record BoundRepository(
    string ClassName,
    string PropertyName,
    ContextEntity Entity,
    string? DeclaredAccessibility,
    IReadOnlyList<BoundQuery> Queries
)
{
    /// <summary>The accessibility of the repository, which its property on the context repeats.</summary>
    public string Accessibility =>
        DeclaredAccessibility ?? (Entity.IsPublic ? "public" : "internal");
}
