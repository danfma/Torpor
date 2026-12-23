using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The rules of a <c>Page</c> parameter, which a query applies as <c>Skip</c> and <c>Take</c>
/// (ADR-0023, Amendment 5): at most one, not optional, and only for a query over criteria that
/// returns a list, since a count, an exists test and one entity have no pages.
/// </summary>
internal static class PageRules
{
    /// <summary>TORP0077 for what a signature or <c>[Query]</c> method cannot do with its pages.</summary>
    public static IEnumerable<PipelineDiagnostic> RefusalsOf(
        QueryMethod method,
        ContextEntity read,
        RowsRead rows
    )
    {
        var pages = method.Parameters.Where(parameter => parameter.IsPage).ToList();

        if (pages.Count == 0)
        {
            return [];
        }

        return ReasonOf(method, pages, read, rows) is { } reason
            ? [DeclarationRules.NotAQuery(method, reason)]
            : [];
    }

    /// <summary>TORP0077 for each page of a <c>[Sql]</c> method, whose text does its own paging.</summary>
    public static IEnumerable<PipelineDiagnostic> SqlRefusalsOf(QueryMethod method) =>
        method
            .Parameters.Where(parameter => parameter.IsPage)
            .Select(parameter =>
                DeclarationRules.NotAQuery(
                    method,
                    $"parameter '{parameter.Name}' is a Page, which [Sql] does not apply; write LIMIT :take OFFSET :skip in its text and take the two numbers as int parameters"
                )
            );

    /// <summary>The name of the page a query applies, or <see langword="null"/>.</summary>
    public static string? Of(QueryMethod method) =>
        method
            .Parameters.Where(parameter => parameter.IsPage)
            .Select(parameter => parameter.Name)
            .FirstOrDefault();

    private static string? ReasonOf(
        QueryMethod method,
        List<QueryParameter> pages,
        ContextEntity read,
        RowsRead rows
    )
    {
        if (pages.Count > 1)
        {
            return "it has more than one Page parameter";
        }

        var page = pages[0];

        return ShapeRefusalOf(method, page, read, rows) ?? DeclarationRefusalOf(page);
    }

    /// <summary>Why the result has no page, or <see langword="null"/>.</summary>
    private static string? ShapeRefusalOf(
        QueryMethod method,
        QueryParameter page,
        ContextEntity read,
        RowsRead rows
    )
    {
        // After a 'select', 'long' and 'bool' are one value, not a count.
        var shape = rows switch
        {
            RowsRead.Entities => method.Return.Shape,
            RowsRead.Values => method.Return.SelectedShape,
            _ => ReturnShape.List,
        };

        return shape switch
        {
            ReturnShape.Optional or ReturnShape.Single when rows == RowsRead.Values =>
                $"parameter '{page.Name}' is a Page, and a query that returns one value has no page; remove it, or return ValueTask<IList<T>> of the value",
            ReturnShape.Count or ReturnShape.Exists =>
                $"parameter '{page.Name}' is a Page, which a count or exists query does not apply; remove it",
            ReturnShape.Optional or ReturnShape.Single =>
                $"parameter '{page.Name}' is a Page, and a query that returns one entity has no page; remove it, or return ValueTask<IList<{read.Name}>>",
            _ => null,
        };
    }

    private static string? DeclarationRefusalOf(QueryParameter page)
    {
        if (page.IsNullable)
        {
            return $"parameter '{page.Name}' is a nullable Page, and a query applies the page it is given; declare it without '?', or declare a second method without it";
        }

        return page.IsOptional
            ? $"parameter '{page.Name}' is an optional Page, and the default value of a Page is no page, so a call that omits it throws; remove the default, or declare a second method without it"
            : null;
    }
}
