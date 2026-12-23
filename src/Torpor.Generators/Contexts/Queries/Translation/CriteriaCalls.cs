using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>The criteria calls, as generated code writes them over one entity's columns.</summary>
internal sealed class CriteriaCalls(ContextEntity entity)
{
    private const string Functions = "global::Torpor.Sessions.Queries.Criteria.Functions";

    private const string Restrictions = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    public string Column(ContextColumn column) => $"{entity.ColumnsType}.{column.Name}";

    /// <summary>An array is passed as it is, and any other collection as the array it was read into.</summary>
    public string In(ContextColumn column, QueryParameter values, string local) =>
        values.Element is { Collection: CollectionKind.Array }
            ? $"{Column(column)}.In(@{values.Name})"
            : $"{Column(column)}.In({local})";

    public string Value(string type, string code) =>
        $"{Functions}.Value<{entity.Type}, {type}>({code})";

    public string Function(FunctionSignature signature, IReadOnlyList<string> arguments)
    {
        if (signature.Factory is { } factory)
        {
            return $"{Functions}.{factory}({string.Join(", ", arguments)})";
        }

        var written = new[] { SymbolDisplay.FormatLiteral(signature.Name, quote: true) };

        return $"{Functions}.Call<{entity.Type}, {signature.Result}>({string.Join(", ", written.Concat(arguments))})";
    }

    public string Ordering(ContextColumn column, bool descending) =>
        descending ? $"{Column(column)}.Desc()" : Column(column);

    public static string IsTrue(string subject) => $"{Functions}.IsTrue({subject})";

    public static string Compare(string subject, ComparisonOperator comparison, string value) =>
        $"{subject}.{MethodOf(comparison)}({value})";

    public static string IsNull(string subject, bool negated) =>
        $"{subject}.{(negated ? "IsNotNull" : "IsNull")}()";

    /// <summary>
    /// The local that holds the elements of a collection that is no array: a name that no
    /// parameter has, nor the local of another.
    /// </summary>
    public static string LocalOf(QueryParameter values, IReadOnlyList<QueryParameter> parameters)
    {
        var name = "__" + values.Name;
        var local = name;

        for (
            var suffix = 1;
            parameters.Any(other =>
                other.Name == local || other != values && "__" + other.Name == local
            );
            suffix++
        )
        {
            local = $"{name}_{suffix}";
        }

        return local;
    }

    public static string Junction(bool isOr, IReadOnlyList<string> terms) =>
        $"{Restrictions}.{(isOr ? "Or" : "And")}({string.Join(", ", terms)})";

    public static string Not(string term) => $"{Restrictions}.Not({term})";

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
