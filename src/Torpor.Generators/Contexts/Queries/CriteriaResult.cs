using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// Writes a query over criteria: the calls that compose it, then the one that the return type asks
/// for, the same for every kind of query that is criteria. A query gives the criterion of each
/// <c>Where</c>, the key of each <c>OrderBy</c> and the association parameters to fetch.
/// </summary>
internal static class CriteriaResult
{
    public static void Write(
        CodeWriter code,
        QueryMethod method,
        ReturnShape shape,
        QueryTarget target,
        IEnumerable<string> filters,
        IEnumerable<string> orderings,
        IEnumerable<string> fetches,
        string name,
        string modifiers
    )
    {
        var criteria =
            $"this.{target.SessionField}.Query<{target.Entity.Type}>()"
            + string.Concat(filters.Select(filter => $".Where({filter})"))
            + string.Concat(orderings.Select(ordering => $".OrderBy({ordering})"))
            + string.Concat(fetches.Select(fetch => $".Fetch(@{fetch})"));

        var isAwaited = shape is ReturnShape.Single or ReturnShape.Exists;

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => "@" + parameter.Name)
            .FirstOrDefault()
            ?? "";

        code.Line($"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature} =>");
        code.Lines(BodyOf(shape, criteria, token, name).Select(line => "    " + line));
    }

    private static IEnumerable<string> BodyOf(
        ReturnShape shape,
        string criteria,
        string token,
        string name
    )
    {
        var noRow = GeneratedSyntax.Literal(
            $"{name} found no row, and its return type promises exactly one."
        );

        return shape switch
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
