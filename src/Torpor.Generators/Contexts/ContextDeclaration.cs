using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A class that carries <c>[Aggregate]</c>, as the reader found it across all its parts. It
/// compares by value, so the pipeline can cache it, except for the <see cref="SourceAnchor"/>s
/// it and its parts hold: an anchor is equal only for the same syntax tree instance, so a
/// declaration read again after an edit of one of its files is another value.
/// <see cref="ContainingTypes"/> are the headers of the types it is nested in, outermost first
/// (<c>partial class Module</c>); <see cref="IsVisibleOutsideItsAssembly"/> says whether the class
/// and every type it is nested in can be named from another assembly; <see cref="Problem"/> is
/// the rule that keeps the class from being a context, or <see langword="null"/>.
/// </summary>
internal sealed record ContextDeclaration(
    string? Namespace,
    EquatableArray<string> ContainingTypes,
    string Name,
    string HintName,
    bool IsVisibleOutsideItsAssembly,
    ContextClassProblem? Problem,
    SourceAnchor Class,
    EquatableArray<AggregateDeclaration> Aggregates,
    EquatableArray<RepositoryPart> Parts,
    EquatableArray<DeclaredFunction> Functions,
    EquatableArray<PipelineDiagnostic> FunctionRefusals,
    EquatableArray<RefusedFunction> RefusedFunctions
)
{
    /// <summary>The part the user declared for the repository of an aggregate, or <see langword="null"/> when there is none.</summary>
    public RepositoryPart? PartOf(AggregateDeclaration aggregate) =>
        Parts.FirstOrDefault(part => part.Name == aggregate.RepositoryName);
}
