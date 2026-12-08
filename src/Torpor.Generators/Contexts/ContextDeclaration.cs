using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A class that carries <c>[Aggregate]</c>, as the reader found it across all its parts: only
/// strings and value types, so the pipeline compares it by value. <see cref="ContainingTypes"/>
/// are the headers of the types it is nested in, outermost first (<c>partial class Module</c>);
/// <see cref="Problem"/> is why the class cannot be a context, or <see langword="null"/>.
/// </summary>
internal sealed record ContextDeclaration(
    string? Namespace,
    EquatableArray<string> ContainingTypes,
    string Name,
    string HintName,
    string? Problem,
    SourceAnchor Class,
    EquatableArray<AggregateDeclaration> Aggregates,
    EquatableArray<RepositoryPart> Parts
);
