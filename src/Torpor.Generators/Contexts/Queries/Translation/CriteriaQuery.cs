using System.Collections.Generic;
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

        // A constant written in the text may be obsolete, and nobody can edit the generated file
        // to say that is meant: the parameter a user would pass instead warns at the call.
        code.Line("#pragma warning disable CS0612, CS0618");

        CriteriaResult.Write(
            code,
            method,
            Shape,
            target,
            Filters,
            orderings,
            Fetches,
            name,
            modifiers
        );

        code.Line("#pragma warning restore CS0612, CS0618");
    }
}
