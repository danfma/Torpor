using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Detaches a deleted entity's own element collection bags when its delete flush is accepted
/// (ADR-0036), so re-adding the same instance in the same session re-wraps it with
/// <see cref="StoredRowsState.Empty"/> and <c>Modified = true</c>.
/// </summary>
internal sealed class ElementBagDetacher : ICollectionVisitor
{
    public static ElementBagDetacher Instance { get; } = new();

    private ElementBagDetacher() { }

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
        where TTarget : class { }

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
