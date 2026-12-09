using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>A value-equal bound plan; each query kind owns its concrete plan.</summary>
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
