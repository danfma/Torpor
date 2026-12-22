using System.Collections.Generic;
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
        var isAwaited = plan.Shape is ReturnShape.Single or ReturnShape.Exists;

        code.Line($"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature} =>");
        code.Lines(BodyOf(plan, target, name).Select(line => "    " + line));
    }

    private static IEnumerable<string> BodyOf(SignatureQuery plan, QueryTarget target, string name)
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
