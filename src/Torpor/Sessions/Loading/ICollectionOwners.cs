using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The owners of one entity type a session tracks, as a batch load of one of their collection edges
/// sees them (ADR-0017, Decision 3): it finds the other uninitialized collections of the edge.
/// </summary>
internal interface ICollectionOwners
{
    /// <summary>Tells whether the session tracks this instance under the identifier it holds now.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    bool Tracks(object owner);

    /// <summary>
    /// Collects, in tracking order from <paramref name="mark"/>, the owners other than
    /// <paramref name="touched"/> whose collection of the edge is an uninitialized bag of
    /// <paramref name="loader"/> that belongs to them, until <paramref name="limit"/> are collected.
    /// An entry that fails a condition is skipped, never an error.
    /// </summary>
    /// <returns>The first entry index it did not examine.</returns>
    int Collect<TChild>(
        CollectionFieldReader field,
        CollectionLoader<TChild> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    )
        where TChild : class;

    /// <summary>Collects tracked owners whose element collection bag for <paramref name="edge"/> is uninitialized.</summary>
    int CollectElements<TElement>(
        ElementCollectionEdge edge,
        ElementCollectionLoader<TElement> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    );
}
