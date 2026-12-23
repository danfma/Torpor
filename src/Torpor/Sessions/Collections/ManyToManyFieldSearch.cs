using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>Looks for one list among the many-to-many fields of an owner; changes nothing.</summary>
internal sealed class ManyToManyFieldSearch(object list) : ICollectionVisitor
{
    /// <summary>Gets whether a field held the list.</summary>
    public bool Found { get; private set; }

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
        where TTarget : class => Found |= ReferenceEquals(field, list);

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId> { }
}
