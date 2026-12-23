using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// What composes a query over criteria: the criterion of each <c>Where</c>, the key of each
/// <c>OrderBy</c>, the association parameters to fetch, the collections refused as absent before
/// any of it is built and the <c>Page</c> parameter, if there is one.
/// </summary>
internal sealed record CriteriaClauses(
    IEnumerable<string> Filters,
    IEnumerable<string> Orderings,
    IEnumerable<string> Fetches,
    IReadOnlyList<QueryParameter> Guarded,
    string? Page
);

/// <summary>
/// Writes a query over criteria: the calls that compose it, then the one that the return type asks
/// for, the same for every kind of query that is criteria.
/// </summary>
internal static class CriteriaResult
{
    public static void Write(
        CodeWriter code,
        QueryMethod method,
        ReturnShape shape,
        QueryTarget target,
        CriteriaClauses clauses,
        string name,
        string modifiers
    )
    {
        var criteria =
            $"this.{target.SessionField}.Query<{target.Entity.Type}>()"
            + string.Concat(clauses.Filters.Select(filter => $".Where({filter})"))
            + string.Concat(clauses.Orderings.Select(ordering => $".OrderBy({ordering})"))
            + string.Concat(clauses.Fetches.Select(fetch => $".Fetch(@{fetch})"))
            + (clauses.Page is { } page ? $".Skip(@{page}.Skip).Take(@{page}.Take)" : "");

        var isAwaited = shape is ReturnShape.Single or ReturnShape.Exists;

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => "@" + parameter.Name)
            .FirstOrDefault()
            ?? "";

        var header = $"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature}";
        var result = BodyOf(shape, criteria, token, name).ToList();

        if (clauses.Guarded.Count == 0)
        {
            code.Line(header + " =>");
            code.Lines(result.Select(line => "    " + line));

            return;
        }

        code.Open(header);

        foreach (var parameter in clauses.Guarded)
        {
            Guard(code, parameter);
        }

        code.Line();
        code.Line("return " + result[0]);
        code.Lines(result.Skip(1).Select(line => "    " + line));
        code.Close();
    }

    private static void Guard(CodeWriter code, QueryParameter parameter)
    {
        var name = "@" + parameter.Name;

        if (parameter.Element is { Collection: CollectionKind.ImmutableArray })
        {
            code.Open($"if ({name}.IsDefault)");
            code.Line($"throw new {GeneratedSyntax.ArgumentNullException}(nameof({name}));");
            code.Close();

            return;
        }

        code.Line($"{GeneratedSyntax.ArgumentNullException}.ThrowIfNull({name}, nameof({name}));");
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
