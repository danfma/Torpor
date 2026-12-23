using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// What composes a query over criteria: the criterion of each <c>Where</c>, the key of each
/// <c>OrderBy</c>, the association parameters to fetch, the collections <c>Contains</c> takes,
/// which are checked and read before any of it is built, and the <c>Page</c> parameter, if there is
/// one.
/// </summary>
internal sealed record CriteriaClauses(
    IEnumerable<string> Filters,
    IEnumerable<string> Orderings,
    IEnumerable<string> Fetches,
    IReadOnlyList<QueryParameter> Contained,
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
        string modifiers,
        ResultProjection projection
    )
    {
        var criteria =
            $"this.{target.SessionField}.Query<{target.Entity.Type}>()"
            + string.Concat(clauses.Filters.Select(filter => $".Where({filter})"))
            + string.Concat(clauses.Orderings.Select(ordering => $".OrderBy({ordering})"))
            + string.Concat(clauses.Fetches.Select(fetch => $".Fetch(@{fetch})"))
            + (clauses.Page is { } page ? $".Skip(@{page}.Skip).Take(@{page}.Take)" : "")
            // A second row is all it takes to refuse one value, so no more are read.
            + (projection.ReadsOneFromAList ? ".Take(2)" : "")
            + projection.Calls;

        var isAwaited = shape is ReturnShape.Single or ReturnShape.Exists;

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => "@" + parameter.Name)
            .FirstOrDefault()
            ?? "";

        var header = $"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature}";

        var result = (
            projection.ReadsOneFromAList
                ? TheOnlyRowOf(criteria, token, name, method.Parameters)
                : BodyOf(shape, criteria, token, name)
        ).ToList();

        if (clauses.Contained.Count == 0)
        {
            code.Line(header + " =>");
            code.Lines(result.Select(line => "    " + line));

            return;
        }

        code.Open(header);

        foreach (var collection in clauses.Contained)
        {
            Guard(code, collection);
            Read(code, collection, method.Parameters);
        }

        code.Line();
        code.Line("return " + result[0]);
        code.Lines(result.Skip(1).Select(line => "    " + line));
        code.Close();
    }

    /// <summary>
    /// A null array is an empty span to <c>In</c>, and so is a default <c>ImmutableArray</c>, so
    /// <c>!Contains</c> of one would read every row; a null collection would throw without naming
    /// the parameter. A struct of any other type is never null, and testing it would box it.
    /// </summary>
    private static void Guard(CodeWriter code, QueryParameter parameter)
    {
        if (
            parameter.Element is
            { Collection: CollectionKind.Value or CollectionKind.ValueByInterface }
        )
        {
            return;
        }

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

    /// <summary>
    /// Reads a collection that is no array once, since it may give its elements only once and
    /// several tests may take it. A spread takes the type's own <c>GetEnumerator</c>, which need
    /// not give the element, so a reference type is read through the interface it declares its
    /// elements by; a struct is spread, which does not box it, unless its enumerator gives
    /// something else.
    /// </summary>
    private static void Read(
        CodeWriter code,
        QueryParameter parameter,
        IEnumerable<QueryParameter> parameters
    )
    {
        if (parameter.Element is not { Collection: not CollectionKind.Array } element)
        {
            return;
        }

        var values = element.Collection
            is CollectionKind.Reference
                or CollectionKind.ValueByInterface
            ? $"global::System.Linq.Enumerable.ToArray<{element.Type}>(@{parameter.Name})"
            : $"[.. @{parameter.Name}]";

        code.Line($"{element.Type}[] {QueryLocals.Of(parameter.Name, parameters)} = {values};");
    }

    /// <summary>
    /// The one row of a list of two at most, which fails as <c>UniqueResult</c> does on a second one; a NULL the
    /// column cannot hold fails while the list is read.
    /// </summary>
    private static IEnumerable<string> TheOnlyRowOf(
        string criteria,
        string token,
        string name,
        IEnumerable<QueryParameter> parameters
    )
    {
        var row = QueryLocals.OfTheRow([.. parameters]);

        var noRow = GeneratedSyntax.Literal(NoRow(name));

        var severalRows = GeneratedSyntax.Literal(
            $"{name} found more than one row, and its return type promises exactly one."
        );

        return
        [
            $"(await {criteria}.ListAsync({token}).ConfigureAwait(false)) switch",
            "{",
            $"    [var {row}] => {row},",
            $"    [] => throw new {GeneratedSyntax.InvalidOperationException}({noRow}),",
            $"    _ => throw new global::Torpor.Sessions.Queries.NonUniqueResultException({severalRows}),",
            "};",
        ];
    }

    private static string NoRow(string name) =>
        $"{name} found no row, and its return type promises exactly one.";

    private static IEnumerable<string> BodyOf(
        ReturnShape shape,
        string criteria,
        string token,
        string name
    )
    {
        var noRow = GeneratedSyntax.Literal(NoRow(name));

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
