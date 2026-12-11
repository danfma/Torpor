using System.Collections.Generic;
using Torpor.Generators.Emission;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>A bound plan owned by its query kind; the pipeline does not compare bound plans.</summary>
internal abstract record QueryPlan
{
    public abstract void Write(
        CodeWriter code,
        QueryMethod method,
        QueryTarget target,
        string name,
        string modifiers
    );

    /// <summary>
    /// The classes the plan reads rows into, whose projections the file that holds the query
    /// declares as <c>file</c> types, since a <c>file</c> type is seen only in its own file.
    /// </summary>
    public virtual IEnumerable<ProjectedType> Projections => [];
}
