namespace Torpor.Sessions.Queries;

/// <summary>
/// A struct entity row source that <see cref="SqlEntityQuery{TEntity, TRows}"/> prepares with the
/// call's execution state (staging and read mode) right before running.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal interface ISqlEntityRows<TEntity> : IEntityRows<TEntity>
    where TEntity : class
{
    /// <summary>Applies the run-time read options resolved when a native entity query executes.</summary>
    /// <param name="origin">The session running the query.</param>
    /// <param name="staged">Whether the call stages its new entities.</param>
    /// <param name="readOnly">The query's explicit read-only setting, if any.</param>
    void Prepare(IQueryOrigin origin, bool staged, bool? readOnly);
}
