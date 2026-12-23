using System.Collections.Generic;
using Torpor.Generators.Emission;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// A bound <c>[Query]</c>: its clauses, as the calls a user would write over the entity's columns,
/// and the result its return type asks for.
/// </summary>
internal sealed record CriteriaQuery(
    ReturnShape Shape,
    CriteriaClauses Clauses,
    ProjectedSelect? Select = null
) : QueryPlan
{
    public override IEnumerable<ProjectedType> Projections =>
        Select?.Projected is { } projected ? [projected] : [];

    public override void Write(
        CodeWriter code,
        QueryMethod method,
        QueryTarget target,
        string name,
        string modifiers
    )
    {
        // A count takes no order, so none is built for one.
        var clauses = Shape is ReturnShape.Count or ReturnShape.Exists
            ? Clauses with
            {
                Orderings = [],
            }
            : Clauses;

        CriteriaResult.Write(
            code,
            method,
            Shape,
            target,
            clauses,
            name,
            modifiers,
            Select is null
                ? ResultProjection.None
                : new ResultProjection(Select.Calls(target.Entity), Select.ReadsOneFromAList)
        );
    }
}
