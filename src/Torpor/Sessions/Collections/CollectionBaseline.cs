using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The collection visit of a promotion (ADR-0032, Decision 5): a read-only owner that becomes
/// writable takes its instance's current state as its baseline, and so do its collections. Each
/// bag of the owner that was changed while it was read-only takes its current membership as the
/// membership it was read with, so the change is not written and a later change is compared with
/// it. Nothing is loaded and nothing is cascaded to the members.
/// </summary>
/// <remarks>
/// A field that holds another owner's bag or a plain list is left as it is: the flush refuses the
/// first and handles the second as it does for any loaded owner.
/// </remarks>
internal sealed class CollectionBaseline : ICollectionVisitor
{
    private static readonly CollectionBaseline Instance = new();

    private CollectionBaseline() { }

    /// <summary>Gets the value a promoted owner hands its collection fields to.</summary>
    /// <param name="owner">The promoted entity.</param>
    /// <param name="loaders">The session's loaders of the entity's collections.</param>
    /// <returns>The visit of the entity.</returns>
    public static CollectionCascade Enter(object owner, ICollectionLoaders loaders) =>
        new(Instance, owner, CascadeMode.Loaded, loaders);

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (field is PersistentBag<TChild> bag && !CollectionField.IsShared(bag, visit.Owner))
        {
            bag.Rebaseline();
        }
    }

    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class
    {
        if (field is PersistentBag<TTarget> bag && !CollectionField.IsShared(bag, visit.Owner))
        {
            bag.Rebaseline();
        }
    }

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (
            field is PersistentElementBag<TElement> bag
            && !PersistentElementBag<TElement>.IsShared(bag, visit.Owner)
        )
        {
            bag.Rebaseline();
        }
    }
}
