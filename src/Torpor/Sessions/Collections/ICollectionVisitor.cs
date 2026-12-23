using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>The generated collection visit, either executing cascades or inspecting writes.</summary>
internal interface ICollectionVisitor
{
    /// <summary>Stops the walk when no further owners or trackers are needed.</summary>
    bool IsComplete => false;

    /// <summary>
    /// Whether the visit decides what gets written, as the flush and its dry run do. No default:
    /// a guard on a field relies on every visitor answering.
    /// </summary>
    bool DecidesWrites { get; }

    /// <summary>
    /// Whether the visit evicts the entity, so its many-to-many fields detach the session's bags.
    /// No default, for the same reason as <see cref="DecidesWrites"/>.
    /// </summary>
    bool Detaches { get; }

    void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>;

    void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>;
}
