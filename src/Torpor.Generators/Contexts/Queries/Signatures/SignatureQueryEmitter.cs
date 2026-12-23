using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>Writes signature criteria through the private session field, independent of user members.</summary>
internal static class SignatureQueryEmitter
{
    public static void Write(
        CodeWriter code,
        QueryMethod method,
        SignatureQuery plan,
        QueryTarget target,
        string name,
        string modifiers
    )
    {
        CriteriaResult.Write(
            code,
            method,
            plan.Shape,
            target,
            new CriteriaClauses(
                plan.Filters.Select(filter =>
                    $"{target.Entity.ColumnsType}.{filter.Column}.Eq(@{filter.Parameter})"
                ),
                [],
                plan.Fetches,
                [],
                plan.Page
            ),
            name,
            modifiers,
            projection: "",
            readsOneFromAList: false
        );
    }
}
