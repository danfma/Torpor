using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Lets go of the element collection and many-to-many bags of an entity the session stops tracking,
/// by an accepted delete flush or an eviction (ADR-0036, ADR-0035), so adding the same instance again
/// writes their rows: a many-to-many bag is detached, and the loader of an element collection records
/// the owner as gone.
/// </summary>
internal sealed class UntrackedOwnerCollections : ICollectionVisitor
{
    public static UntrackedOwnerCollections Instance { get; } = new();

    private UntrackedOwnerCollections() { }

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
        where TTarget : class => visit.DetachManyToMany(index, field);

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (visit.Loaders is IElementCollectionLoaders elementLoaders)
        {
            elementLoaders.ElementCollection<TElement>(index).OwnerChanges.OwnerGone(visit.Owner);
        }
    }
}
