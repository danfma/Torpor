using System;
using System.Collections.Generic;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>The criteria calls, as generated code writes them over one entity's columns.</summary>
internal sealed class CriteriaCalls(ContextEntity entity)
{
    private const string Restrictions = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    public string Column(ContextColumn column) => $"{entity.ColumnsType}.{column.Name}";

    public string Compare(ContextColumn column, ComparisonOperator comparison, string value) =>
        $"{Column(column)}.{MethodOf(comparison)}({value})";

    public string IsNull(ContextColumn column, bool negated) =>
        $"{Column(column)}.{(negated ? "IsNotNull" : "IsNull")}()";

    /// <summary>An array is passed as it is; any other collection is spread into one.</summary>
    public string In(ContextColumn column, QueryParameter values) =>
        values.Type.EndsWith("[]", StringComparison.Ordinal)
            ? $"{Column(column)}.In(@{values.Name})"
            : $"{Column(column)}.In([.. @{values.Name}])";

    public static string Junction(bool isOr, IReadOnlyList<string> terms) =>
        $"{Restrictions}.{(isOr ? "Or" : "And")}({string.Join(", ", terms)})";

    public static string Not(string term) => $"{Restrictions}.Not({term})";

    public string Ordering(ContextColumn column, bool descending) =>
        descending ? $"{Column(column)}.Desc()" : Column(column);

    private static string MethodOf(ComparisonOperator comparison) =>
        comparison switch
        {
            ComparisonOperator.Equal => "Eq",
            ComparisonOperator.NotEqual => "Ne",
            ComparisonOperator.Less => "Lt",
            ComparisonOperator.LessOrEqual => "Le",
            ComparisonOperator.Greater => "Gt",
            ComparisonOperator.GreaterOrEqual => "Ge",
            _ => throw new ArgumentOutOfRangeException(nameof(comparison)),
        };
}
