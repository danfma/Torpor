using System;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The checks and C# shared by every query that compares a mapped member with a method
/// parameter: the member resolves to a typed column, can be queried, and has the parameter's type.
/// </summary>
internal static class ColumnComparison
{
    public static string MemberList(ContextEntity entity) =>
        string.Join(
            ", ",
            entity.Columns.Where(column => column.IsQueryable).Select(column => column.Path)
        );

    /// <summary>
    /// The column at <paramref name="path"/>, or a problem: unknown member, a whole component, or a
    /// generated version.
    /// </summary>
    public static ContextColumn Resolve(
        ContextEntity entity,
        string path,
        string context,
        int position,
        int length
    )
    {
        var column = entity.ColumnAt(path);

        if (column is null)
        {
            var parts = entity.ComponentPaths(path);

            throw parts.Length > 0
                ? Problem(
                    ContextDiagnostics.ComponentCompared,
                    position,
                    length,
                    context,
                    path,
                    string.Join(", ", parts)
                )
                : Problem(
                    ContextDiagnostics.UnknownMember,
                    position,
                    length,
                    context,
                    entity.Name,
                    path,
                    MemberList(entity)
                );
        }

        return column.IsQueryable
            ? column
            : throw Problem(ContextDiagnostics.NotQueryable, position, length, context, path);
    }

    /// <summary>Checks that <paramref name="parameter"/> has the column's value type (nullability ignored).</summary>
    public static QueryProblem? TypeProblem(
        ContextEntity entity,
        ContextColumn column,
        MethodParameter parameter,
        int position,
        int length
    ) =>
        string.Equals(parameter.Type, column.ValueType, StringComparison.Ordinal)
            ? null
            : new QueryProblem(
                ContextDiagnostics.ParameterTypeMismatch,
                position,
                length,
                [
                    parameter.Name,
                    parameter.Display,
                    $"{entity.Name}.{column.Path}",
                    Readable(column.ValueType),
                ],
                position < 0 ? parameter.Span : null
            );

    public static string Criterion(
        ContextEntity entity,
        ContextColumn column,
        string method,
        string argument
    ) => $"{entity.ColumnsType}.{column.CriteriaName}.{method}({argument})";

    public static QueryProblemException Problem(
        Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor,
        int position,
        int length,
        params string[] arguments
    ) => new(new QueryProblem(descriptor, position, length, arguments));

    private static string Readable(string type) => type.Replace("global::", "");
}
