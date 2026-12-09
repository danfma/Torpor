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

        var isAwaited = plan.Shape is ReturnShape.Single or ReturnShape.Exists;

        code.Line($"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature} =>");
        code.Lines(BodyOf(plan, repository, name).Select(line => "    " + line));
    }

    /// <summary>
    /// The criteria calls of a plan. They start from the repository's own session field and not
    /// from its <c>Query()</c>: a query the binder refused, or a member the user wrote, may have
    /// taken that name.
    /// </summary>
    private static IEnumerable<string> BodyOf(
        SignatureQuery plan,
        BoundRepository repository,
        string name
    )
    {
        var entity = repository.Entity;

        var filters = plan.Filters.Select(filter =>
            $".Where({entity.ColumnsType}.{filter.Column}.Eq(@{filter.Parameter}))"
        );

        var criteria =
            $"this.{repository.SessionField}.Query<{entity.Type}>()" + string.Concat(filters);

        var token = plan.CancellationToken is { } parameter ? "@" + parameter : "";

        var noRow = GeneratedSyntax.Literal(
            $"{name} found no row, and its return type promises exactly one."
        );

        return plan.Shape switch
        {
            ReturnShape.List => [$"{criteria}.ListAsync({token});"],
            ReturnShape.Optional => [$"{criteria}.UniqueResultAsync({token});"],
            ReturnShape.Count => [$"{criteria}.CountAsync({token});"],
            ReturnShape.Exists =>
            [
                $"await {criteria}.CountAsync({token}).ConfigureAwait(false) > 0;",
            ],
            _ =>
            [
                $"await {criteria}.UniqueResultAsync({token}).ConfigureAwait(false)",
                $"?? throw new {GeneratedSyntax.InvalidOperationException}({noRow});",
            ],
        };
    }
}
