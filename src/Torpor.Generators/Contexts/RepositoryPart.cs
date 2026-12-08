using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A class the user nested in a context and that is, or looks like, a repository: its name, the
/// accessibility it declares and its partial methods that have no implementation.
/// </summary>
internal sealed record RepositoryPart(
    string Name,
    string Accessibility,
    SourceAnchor Class,
    EquatableArray<QueryMethod> Methods
);
