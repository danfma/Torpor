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
        var entity = target.Entity;

        var filters = plan.Filters.Select(filter =>
            $".Where({entity.ColumnsType}.{filter.Column}.Eq(@{filter.Parameter}))"
        );

        var fetches = plan.Fetches.Select(fetch => $".Fetch(@{fetch})");

        var criteria =
            $"this.{target.SessionField}.Query<{entity.Type}>()"
            + string.Concat(filters)
            + string.Concat(fetches);

        CriteriaResult.Write(code, method, plan.Shape, criteria, name, modifiers);
    }
}
