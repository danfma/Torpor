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
}
