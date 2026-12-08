using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The repository of one aggregate: the names of its class, of its property on the context and of
/// the field behind that property, its entity, the forwarders it
/// gets and its queries. <see cref="DeclaredAccessibility"/> is the accessibility of the part the
/// user declared, or <see langword="null"/> when there is none and the generator decides it.
/// </summary>
internal sealed record BoundRepository(
    string ClassName,
    string PropertyName,
    string FieldName,
    ContextEntity Entity,
    string? DeclaredAccessibility,
    IReadOnlyList<Forwarder> Forwarders,
    IReadOnlyList<BoundQuery> Queries
)
{
    /// <summary>The accessibility of the repository, which its property on the context repeats.</summary>
    public string Accessibility =>
        DeclaredAccessibility ?? (Entity.IsPublic ? "public" : "internal");
}
