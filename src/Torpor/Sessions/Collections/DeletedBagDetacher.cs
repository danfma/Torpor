using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Detaches a deleted entity's own element collection and many-to-many bags when its delete flush
/// is accepted (ADR-0036, ADR-0035), so re-adding the same instance in the same session wraps them
/// again and writes their rows.
/// </summary>
internal sealed class DeletedBagDetacher : ICollectionVisitor
{
    public static DeletedBagDetacher Instance { get; } = new();

    private DeletedBagDetacher() { }

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> { }

    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class
    {
        visit.Loaders.ManyToMany<TTarget>(index).CreatedJoin?.OwnerDeleted(visit.Owner);

        // The delete refuses another owner's list before this runs; the owner test keeps the
        // detach to the entity's own list all the same.
        if (
            field is PersistentBag<TTarget> bag
            && ReferenceEquals(bag.Owner, visit.Owner)
            && visit.Loaders.HoldsManyToMany(index, bag.Loader)
        )
        {
            bag.Detach();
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
            && visit.Loaders is IElementCollectionLoaders elementLoaders
            && elementLoaders.HoldsElement(index, bag.Loader)
        )
        {
            bag.Detach();
        }
    }
}
