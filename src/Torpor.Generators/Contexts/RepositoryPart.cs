using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A class the user nested in a context and that is, or looks like, a repository: its name, the
/// accessibility it declares, its partial methods that are queries, those set aside for an
/// attribute, and the names of all its members, which a generated member must not take.
/// </summary>
internal sealed record RepositoryPart(
    string Name,
    string Accessibility,
    SourceAnchor Class,
    EquatableArray<QueryMethod> Methods,
    EquatableArray<PipelineDiagnostic> SetAside,
    EquatableArray<RepositoryMember> Members,
    string? ShapeProblem,
    bool IsVisibleOutsideItsAssembly,
    bool CanTakeImplementations,
    bool IsRecord
);
