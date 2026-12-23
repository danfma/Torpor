using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The rules of an <c>Association&lt;TEntity&gt;</c> parameter, which a query fetches (ADR-0023,
/// Decision 4): it is of the entity the query reads, it is not optional, and the query returns
/// entities, since a count loads nothing.
/// </summary>
internal static class FetchRules
{
    /// <summary>TORP0077 for each association parameter that cannot be fetched.</summary>
    public static IEnumerable<PipelineDiagnostic> RefusalsOf(
        QueryMethod method,
        ContextEntity read,
        RowsRead rows
    )
    {
        foreach (var parameter in method.Parameters)
        {
            if (ReasonOf(method, parameter, read, rows) is { } reason)
            {
                yield return DeclarationRules.NotAQuery(method, reason);
            }
        }
    }

    /// <summary>TORP0077 for each association parameter of a <c>[Sql]</c> method, which fetches none.</summary>
    public static IEnumerable<PipelineDiagnostic> SqlRefusalsOf(QueryMethod method) =>
        method
            .Parameters.Where(parameter => parameter.Fetched is not null)
            .Select(parameter =>
                DeclarationRules.NotAQuery(
                    method,
                    $"parameter '{parameter.Name}' is an association, which [Sql] does not fetch; fetch it in a signature or [Query] query"
                )
            );

    /// <summary>The names of the parameters a query fetches, in order.</summary>
    public static IReadOnlyList<string> Of(QueryMethod method) =>
        method
            .Parameters.Where(parameter => parameter.Fetched is not null)
            .Select(parameter => parameter.Name)
            .ToList();

    private static string? ReasonOf(
        QueryMethod method,
        QueryParameter parameter,
        ContextEntity read,
        RowsRead rows
    )
    {
        if (parameter.Fetched is not { } fetched)
        {
            return null;
        }

        if (rows == RowsRead.Values)
        {
            return $"parameter '{parameter.Name}' fetches an association, but a query with a 'select' reads no entity to fill; remove it";
        }

        if (
            rows == RowsRead.Entities
            && method.Return.Shape is ReturnShape.Count or ReturnShape.Exists
        )
        {
            return $"parameter '{parameter.Name}' fetches an association, which a count or exists query does not load; remove it";
        }

        if (fetched.Identity != read.Identity)
        {
            return $"parameter '{parameter.Name}' fetches an association of '{fetched.Name}', but the query reads '{read.Name}'; take an Association<{read.Name}>";
        }

        return parameter.IsNullable
            ? $"parameter '{parameter.Name}' is a nullable association, and a query fetches each one it is given; declare it without '?'"
            : null;
    }
}
