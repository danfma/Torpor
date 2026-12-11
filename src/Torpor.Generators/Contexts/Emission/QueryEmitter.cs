using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Queries;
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
        var name = $"{context.Name}.{repository.ClassName}.{method.Name}";

        if (query.Plan is not { } plan)
        {
            WriteRefusal(code, name, method, "its declaration has a Torpor build error.");

            return;
        }

        code.Line(GeneratedSyntax.Attribute);
        plan.Write(code, method, repository.Target, name, ModifiersOf(method));
    }

    /// <summary>Writes a generated throwing implementation naming the refused query and its reason.</summary>
    public static void WriteRefusal(
        CodeWriter code,
        string qualifiedName,
        QueryMethod method,
        string reason
    )
    {
        var modifiers = ModifiersOf(method);
        var refusal = GeneratedSyntax.Literal($"{qualifiedName} was not generated: {reason}");
        code.Line(GeneratedSyntax.Attribute);
        code.Line($"{modifiers}partial {method.Signature} =>");
        code.Line($"    throw new {GeneratedSyntax.NotSupportedException}({refusal});");
    }

    private static string ModifiersOf(QueryMethod method) =>
        method.Modifiers.Length == 0 ? "" : method.Modifiers + " ";
}
