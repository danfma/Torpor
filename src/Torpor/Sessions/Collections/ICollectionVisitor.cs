using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The generated collection visit, either executing cascades or inspecting writes.</summary>
internal interface ICollectionVisitor
{
    /// <summary>Stops the walk when no further owners or trackers are needed.</summary>
    bool IsComplete => false;

    void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>;

    void VisitManyToMany<TTarget>(in CollectionCascade visit, int index, ref IList<TTarget> field)
        where TTarget : class;

    void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>;
}
