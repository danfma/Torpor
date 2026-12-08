namespace Torpor.Sessions.Queries;

/// <summary>
/// The transformer of one projection (ADR-0006, Decision 7): one cached, stateless instance per
/// result type and projection. Everything an execution needs (the column map, the factory's caches
/// and conversions) lives in the reader it creates, never here.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
/// <typeparam name="TProjection">The projection that reads it.</typeparam>
internal sealed class ProjectionTransformer<TResult, TProjection> : ResultTransformer<TResult>
    where TResult : class
    where TProjection : IProjection<TResult>
{
    public static readonly ProjectionTransformer<TResult, TProjection> Instance = new();

    private ProjectionTransformer() { }

    internal override RowReader<TResult> CreateReader(
        CompiledCatalog catalog,
        string commandText
    ) =>
        new ProjectionRowReader<TResult, TProjection>(
            catalog.ProjectionColumnMaps.Of(
                ProjectionCacheSlot<TResult, TProjection>.Index,
                TProjection.Shape
            ),
            catalog.Conversions,
            commandText
        );
}
