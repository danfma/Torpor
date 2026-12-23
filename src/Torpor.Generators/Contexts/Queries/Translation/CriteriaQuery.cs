using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// A bound <c>[Query]</c>: its clauses, as the calls a user would write over the entity's columns,
/// and the result its return type asks for.
/// </summary>
internal sealed record CriteriaQuery(ReturnShape Shape, CriteriaClauses Clauses) : QueryPlan
{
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

        CriteriaResult.Write(code, method, Shape, target, clauses, name, modifiers);
    }
}
