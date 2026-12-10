using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>A bound plan owned by its query kind; the pipeline does not compare bound plans.</summary>
internal abstract record QueryPlan
{
    public abstract void Write(
        CodeWriter code,
        QueryMethod method,
        BoundRepository repository,
        string name,
        string modifiers
    );
}
