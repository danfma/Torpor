namespace Torpor.Sessions.Queries;

/// <summary>
/// Where <see cref="ISQLQuery.AddEntity{TEntity}()"/> finds how a command's rows become entities: the
/// session's tracker of the entity and the factory's column maps (ADR-0006, Decisions 8 and 12). A
/// port of its own, apart from <see cref="IQueryOrigin"/>'s execution capabilities, received only by
/// the untyped query.
/// </summary>
internal interface IEntityRowsSource
{
    /// <summary>
    /// Finds or creates the session's tracker of <typeparamref name="TEntity"/> and pairs it with the
    /// entity's column maps, for the rows of one command.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <returns>How the command's rows become entities.</returns>
    /// <exception cref="System.InvalidOperationException">The entity is not mapped in the session's factory.</exception>
    EntityRows<TEntity> EntityRowsOf<TEntity>(string commandText)
        where TEntity : class;

    /// <summary>
    /// <see cref="EntityRowsOf{TEntity}(string)"/>, whose rows refresh the entities they find
    /// tracked (ADR-0023, Amendment 2).
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <param name="refresh">What a tracked row does to its entity.</param>
    /// <returns>How the command's rows become entities.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The entity is not mapped in the session's factory, or <paramref name="refresh"/> is
    /// <see cref="EntityRefresh.Version"/> and the entity has no version column.
    /// </exception>
    EntityRows<TEntity> EntityRowsOf<TEntity>(string commandText, EntityRefresh refresh)
        where TEntity : class;
}
