using System.Collections.Generic;
using Torpor.Generators.Contexts.Queries;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The repository of one aggregate: the names of its class, of its property on the context and of
/// the field behind that property, its entity, the private field that holds its session (a name
/// no member of the user's part has), whether it gets the <c>Session</c> property (not when a
/// refused query took the name), the forwarders it
/// gets and its queries. <see cref="DeclaredAccessibility"/> is the accessibility of the part the
/// user declared, or <see langword="null"/> when there is none and the generator decides it.
/// </summary>
internal sealed record BoundRepository(
    AggregateDeclaration Declaration,
    ContextEntity Entity,
    RepositorySurface Surface,
    IReadOnlyList<BoundQuery> Queries
)
{
    public string ClassName => Declaration.RepositoryName;

    public string PropertyName => Declaration.PropertyName;

    public string FieldName => Declaration.FieldName;

    public string? DeclaredAccessibility => Surface.DeclaredAccessibility;

    public string SessionField => Surface.SessionField;

    /// <summary>What a query plan needs of this repository.</summary>
    public QueryTarget Target => new(Entity, SessionField);

    public bool HasSessionProperty => Surface.HasSessionProperty;

    public IEnumerable<Forwarder> Forwarders => Surface.Forwarders;

    /// <summary>The accessibility of the repository, which its property on the context repeats.</summary>
    public string Accessibility =>
        DeclaredAccessibility ?? (Entity.IsPublic ? "public" : "internal");
}
