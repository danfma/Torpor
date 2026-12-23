using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// TORP0078 for a query whose rows are of a subtype no row can be of: a query of either kind would
/// have nothing to return.
/// </summary>
internal static class RowlessResult
{
    public static PipelineDiagnostic RefusalOf(QueryMethod method, string queryKind) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.UnsupportedQueryResult,
            method.Return.Type,
            method.Name,
            method.Return.Display,
            $", which {queryKind} cannot produce: no row can be of '{method.Return.RowName}', an abstract subclass with no concrete type below it (TORP0168); map a concrete type below it, or remove the method"
        );
}
