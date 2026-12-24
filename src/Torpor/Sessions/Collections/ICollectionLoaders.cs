namespace Torpor.Sessions.Collections;

/// <summary>The loaders of the collections of one entity type in a session, by declaration index.</summary>
internal interface ICollectionLoaders
{
    /// <summary>Gets the session's loader of one collection edge.</summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="index">The position of the collection among the entity's one-to-many edges.</param>
    /// <returns>The loader.</returns>
    CollectionLoader<TChild> Collection<TChild>(int index)
        where TChild : class;

    /// <summary>
    /// Tells whether a loader is this session's loader of one collection edge, without the generic
    /// call and cast of <see cref="Collection{TChild}"/>: the cascade pass's test for a bag it can
    /// skip. An implementation that cannot tell answers <see langword="false"/>, and the pass then
    /// takes the full visit.
    /// </summary>
    /// <param name="index">The position of the collection among the entity's one-to-many edges.</param>
    /// <param name="loader">The loader a bag holds.</param>
    /// <returns><see langword="true"/> if it is the loader <see cref="Collection{TChild}"/> returns; <see langword="false"/> when unsure.</returns>
    bool Holds(int index, object loader);

    /// <summary>Gets the session's loader of one many-to-many edge.</summary>
    /// <typeparam name="TTarget">The member entity.</typeparam>
    /// <param name="index">The position of the collection among the entity's many-to-many edges.</param>
    /// <returns>The loader.</returns>
    CollectionLoader<TTarget> ManyToMany<TTarget>(int index)
        where TTarget : class;

    /// <summary>Gets whether <paramref name="loader"/> is the one of the many-to-many collection at <paramref name="index"/>.</summary>
    bool HoldsManyToMany(int index, object loader);
}
