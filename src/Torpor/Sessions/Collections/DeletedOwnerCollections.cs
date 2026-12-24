using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Lets go of a deleted entity's own element collection and many-to-many bags when its delete flush
/// is accepted (ADR-0036, ADR-0035), so re-adding the same instance in the same session wraps them
/// again and writes their rows: a many-to-many bag is detached, and the loader of an element
/// collection records the owner as gone, which also covers the eviction of an entity.
/// </summary>
internal sealed class DeletedOwnerCollections : ICollectionVisitor
{
    public static DeletedOwnerCollections Instance { get; } = new();

    private DeletedOwnerCollections() { }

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
