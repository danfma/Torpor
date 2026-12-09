using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Emission;

/// <summary>
/// Emits the implementation of a query method: the declaration repeated, as a partial method must
/// be, and the criteria calls a user would write over the entity's columns (ADR-0023, Decisions 4
/// and 5). A method in error is implemented with a body that throws, so the build reports the
/// Torpor error and not also a missing implementation.
/// </summary>
internal static class QueryEmitter
{
    public static void Write(
        CodeWriter code,
        ContextDeclaration context,
        BoundRepository repository,
        BoundQuery query
    )
    {
        var method = query.Method;
        var modifiers = method.Modifiers.Length == 0 ? "" : method.Modifiers + " ";
        var name = $"{context.Name}.{repository.ClassName}.{method.Name}";

        if (query.Plan is not { } plan)
        {
            var refusal = GeneratedSyntax.Literal(
                $"{name} was not generated: its declaration has a Torpor build error."
            );

            code.Line($"{modifiers}partial {method.Signature} =>");
            code.Line($"    throw new {GeneratedSyntax.NotSupportedException}({refusal});");

            return;
        }

        method.Kind.Write(code, method, plan, repository, name);
    }
}
