using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// The return types of a query of the repository's own entity, which a signature query and
/// <c>[Query]</c> share (TORP0078 and TORP0079, ADR-0023, Decision 4).
/// </summary>
internal static class EntityResultRules
{
    public static PipelineDiagnostic? RefusalOf(
        QueryMethod method,
        ContextSelection selection,
        ContextEntity entity
    )
    {
        var result = method.Return;
        var name = entity.Name;

        if (result.Shape is ReturnShape.Count or ReturnShape.Exists)
        {
            return null;
        }

        var shape = result.EntityShape;

        var returnsRows =
            shape
            is ReturnShape.List
                or ReturnShape.Optional
                or ReturnShape.Single
                or ReturnShape.Oblivious;

        var returnsItsEntity = returnsRows && result.RowIdentity == entity.Identity;

        if (returnsItsEntity && shape != ReturnShape.Oblivious)
        {
            return null;
        }

        if (returnsItsEntity)
        {
            return PipelineDiagnostic.Of(
                ContextDiagnostics.UnsupportedQueryResult,
                result.Type,
                method.Name,
                result.Display,
                $" where nullable reference types are disabled; enable them and return {name}? (zero or one) or {name} (exactly one)"
            );
        }

        if (
            returnsRows
            && result.RowIdentity is { } subtype
            && selection.RowlessRows.Contains(subtype)
        )
        {
            return RowlessResult.RefusalOf(method, "a repository query");
        }

        var returnsAnotherEntity =
            returnsRows && result.RowIdentity is { } row && selection.MappedRows.Contains(row);

        if (returnsAnotherEntity && result.RowName is { } rows)
        {
            return ReturnsOtherRows(method, rows, name);
        }

        return PipelineDiagnostic.Of(
            ContextDiagnostics.UnsupportedQueryResult,
            result.Type,
            method.Name,
            result.Display,
            $", which a repository query cannot produce; return ValueTask<IList<{name}>>, ValueTask<{name}?>, ValueTask<{name}>, ValueTask<long> (count) or ValueTask<bool> (exists)"
        );
    }

    /// <summary>TORP0079: the rows the method returns are not those the query reads.</summary>
    public static PipelineDiagnostic ReturnsOtherRows(
        QueryMethod method,
        string returned,
        string read
    ) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.ResultOfAnotherEntity,
            method.Return.Type,
            $"'{method.Name}' returns '{returned}' rows, but its query reads '{read}'"
        );
}
