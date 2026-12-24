using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Detaches the element collection bags of an entity the session stops tracking, because it was
/// evicted or its delete flush was accepted (ADR-0036): the one in each field and every other one
/// that knows its rows, so giving any of them to the instance again adopts it as a new list.
/// </summary>
internal sealed class ElementBagDetacher : ICollectionVisitor
{
    public static ElementBagDetacher Instance { get; } = new();

    private ElementBagDetacher() { }

    public bool DecidesWrites => false;

    public bool Detaches => false;

    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> { }

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (visit.Loaders is not IElementCollectionLoaders elementLoaders)
        {
            return;
        }

        var loader = elementLoaders.ElementCollection<TElement>(index);

        loader.Snapshots.OwnerGone(visit.Owner);

        // The bag in the field may know no rows yet: unread, or adopted and not written.
        if (field is PersistentElementBag<TElement> bag && ReferenceEquals(bag.Loader, loader))
        {
            bag.Detach();
        }
    }
}
