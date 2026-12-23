using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>TORP0081, which every query that compares a parameter with a column reports.</summary>
internal static class ParameterRules
{
    public static PipelineDiagnostic DoesNotCompare(
        QueryParameter parameter,
        ContextEntity entity,
        ContextColumn column
    ) =>
        Refused(
            parameter,
            $"'{entity.Name}.{column.Name}' compares with '{column.ComparedTypeDisplay}' or a numeric type C# converts to it implicitly"
        );

    public static PipelineDiagnostic Refused(QueryParameter parameter, string reason) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.ParameterTypeDoesNotCompare,
            parameter.Span,
            parameter.Name,
            parameter.TypeDisplay,
            reason
        );

    /// <summary>Whether a value of the parameter's type compares with the column as C# would let it.</summary>
    public static bool Compares(QueryParameter parameter, ContextColumn column) =>
        !parameter.IsNullable
        && (
            parameter.Type == column.ComparedType
            || NumericConversions.IsImplicit(parameter.Type, column.ComparedType)
        );
}
