using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Tests.Contexts;

internal sealed record ProbeQueryPlan : QueryPlan
{
    public override void Write(
        CodeWriter code,
        QueryMethod method,
        QueryTarget target,
        string name,
        string modifiers
    ) =>
        code.Line(
            $"{modifiers}partial {method.Signature} => global::System.Threading.Tasks.ValueTask.FromResult(42L);"
        );
}
