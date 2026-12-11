using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Emission;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Writes a <c>[Sql]</c> query as the call a user could have written: <c>CreateSQLQuery</c> over an
/// interpolated string whose holes are the method's parameters and the mapped names, then the
/// result method of what the rows are read as (ADR-0023, Decisions 4, 6 and 7). It goes through
/// the private session field, never through a member the user can write.
/// </summary>
internal static class SqlQueryEmitter
{
    public static void Write(
        CodeWriter code,
        QueryMethod method,
        SqlQuery plan,
        QueryTarget target,
        string name,
        string modifiers
    )
    {
        var statement = StatementOf(plan, target);
        var token = plan.CancellationToken is { } parameter ? "@" + parameter : "";

        if (plan.Result == SqlResultKind.None)
        {
            code.Open($"{modifiers}async partial {method.Signature}");
            code.Line($"_ = await {statement}.ExecuteUpdateAsync({token}).ConfigureAwait(false);");
            code.Close();

            return;
        }

        var run = $"{statement}{ResultOf(plan)}{ResultMethodOf(plan)}({token})";
        var isAwaited = plan.Cardinality == SqlCardinality.Single;

        code.Line($"{modifiers}{(isAwaited ? "async " : "")}partial {method.Signature} =>");

        if (!isAwaited)
        {
            code.Line($"    {run};");

            return;
        }

        var noRow = GeneratedSyntax.Literal(
            $"{name} found no row, or a NULL, and its return type promises exactly one."
        );

        code.Line($"    await {run}.ConfigureAwait(false)");
        code.Line($"    ?? throw new {GeneratedSyntax.InvalidOperationException}({noRow});");
    }

    /// <summary>The query up to the choice of what the rows are read as: <c>session.CreateSQLQuery($"...")</c>.</summary>
    private static string StatementOf(SqlQuery plan, QueryTarget target) =>
        $"this.{target.SessionField}.CreateSQLQuery({InterpolatedText(plan)})";

    private static string InterpolatedText(SqlQuery plan)
    {
        var text = new StringBuilder("$\"");

        foreach (var piece in plan.Pieces)
        {
            switch (piece)
            {
                case SqlTextPiece sql:
                    text.Append(Escaped(sql.Text));

                    break;
                case SqlParameterPiece parameter:
                    text.Append('{').Append('@').Append(parameter.Parameter).Append('}');

                    break;
                case SqlNamePiece mapped:
                    text.Append("{(").Append(mapped.Expression).Append(")}");

                    break;
            }
        }

        return text.Append('"').ToString();
    }

    /// <summary>
    /// SQL as C# text inside an interpolated string: escapes, a quote escaped (the formatter leaves
    /// it as it is when it adds no quotes of its own) and a brace doubled.
    /// </summary>
    private static string Escaped(string sql) =>
        SymbolDisplay
            .FormatLiteral(sql, quote: false)
            .Replace("\"", "\\\"")
            .Replace("{", "{{")
            .Replace("}", "}}");

    /// <summary>
    /// What the rows are read as: nothing for a scalar, <c>AddEntity</c> for an entity, after
    /// <c>SetReadOnly(true)</c> when the method reads read-only (ADR-0032, Decision 1), the
    /// projection's transformer for a class.
    /// </summary>
    private static string ResultOf(SqlQuery plan) =>
        plan.Result switch
        {
            SqlResultKind.Entity =>
                $"{(plan.ReadOnly ? ".SetReadOnly(true)" : "")}.AddEntity<{plan.Element}>({RefreshOf(plan.Refresh)})",
            SqlResultKind.Dto =>
                $".SetResultTransformer({ContextNames.ResultTransformer}<{plan.Element}>.Generated<{ProjectionNames.StructOf(plan.Projection!)}>())",
            _ => "",
        };

    /// <summary>The result method of the cardinality; a scalar names its type.</summary>
    private static string ResultMethodOf(SqlQuery plan)
    {
        var method = plan.Cardinality == SqlCardinality.List ? ".ListAsync" : ".UniqueResultAsync";

        // A value type is asked for in its nullable form, which is how an absent row or a NULL is told.
        return plan.Result == SqlResultKind.Scalar
            ? $"{method}<{plan.Element}{(plan.ElementIsValueType ? "?" : "")}>"
            : method;
    }

    private static string RefreshOf(SqlRefresh refresh) =>
        refresh switch
        {
            SqlRefresh.Version => $"{ContextNames.EntityRefresh}.Version",
            SqlRefresh.Full => $"{ContextNames.EntityRefresh}.Full",
            SqlRefresh.None => $"{ContextNames.EntityRefresh}.None",
            _ => throw new System.ArgumentOutOfRangeException(
                nameof(refresh),
                refresh,
                "A refused query has no plan, so no undefined refresh reaches the emitter."
            ),
        };
}
