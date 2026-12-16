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
    /// <returns>
    /// How the command's rows become entities, read in <c>ReadMode.NoPromotion</c> until the caller
    /// goes through <see cref="EntityRows{TEntity}.ReadingIn"/> with the mode of the call that runs
    /// them: a caller that does not reads writable and ignores the session's <c>DefaultReadOnly</c>.
    /// </returns>
    /// <exception cref="System.InvalidOperationException">The entity is not mapped in the session's factory.</exception>
    EntityRows<TEntity> EntityRowsOf<TEntity>(string commandText)
        where TEntity : class;
}
