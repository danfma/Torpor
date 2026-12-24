using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Records that the session stops tracking an entity, because it was evicted or its delete flush
/// was accepted (ADR-0036): every element list it had is then detached, the one in the field and
/// any it held before, so giving one to the instance again adopts it as a new list.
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
        if (visit.Loaders is IElementCollectionLoaders elementLoaders)
        {
            elementLoaders.ElementCollection<TElement>(index).OwnerGone(visit.Owner);
        }
    }
}
