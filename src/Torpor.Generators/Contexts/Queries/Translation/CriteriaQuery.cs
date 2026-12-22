using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// A bound <c>[Query]</c>: the criterion of each <c>where</c> clause and the key of each ordering,
/// as the calls a user would write over the entity's columns, the associations it fetches and the
/// result its return type asks for.
/// </summary>
internal sealed record CriteriaQuery(
    ReturnShape Shape,
    IReadOnlyList<string> Filters,
    IReadOnlyList<string> Orderings,
    IReadOnlyList<string> Fetches
) : QueryPlan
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
        var orderings = Shape is ReturnShape.Count or ReturnShape.Exists ? [] : Orderings;

        var criteria =
            $"this.{target.SessionField}.Query<{target.Entity.Type}>()"
            + string.Concat(Filters.Select(filter => $".Where({filter})"))
            + string.Concat(orderings.Select(ordering => $".OrderBy({ordering})"))
            + string.Concat(Fetches.Select(fetch => $".Fetch(@{fetch})"));

        CriteriaResult.Write(code, method, Shape, criteria, name, modifiers);
    }
}
