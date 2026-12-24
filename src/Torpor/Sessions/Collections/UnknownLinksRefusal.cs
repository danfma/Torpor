using System;
using System.Collections.Generic;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The collection visit that comes before a promotion (ADR-0035, Decision 2): a read-only owner is
/// not made writable while an owning many-to-many field holds a replaced list, one with no snapshot
/// of the join rows, for the session cannot take as baseline links it does not know. It changes
/// nothing, so a refused owner stays as it was.
/// </summary>
internal sealed class UnknownLinksRefusal : ICollectionVisitor
{
    private static readonly UnknownLinksRefusal Instance = new();

    private UnknownLinksRefusal() { }

    /// <summary>Gets the value an owner about to be promoted hands its collection fields to.</summary>
    /// <param name="owner">The read-only entity.</param>
    /// <param name="loaders">The session's loaders of the entity's collections.</param>
    /// <param name="host">The tracker of the entity, which names it in a refusal.</param>
    /// <returns>The visit of the entity.</returns>
    public static CollectionCascade Enter(
        object owner,
        ICollectionLoaders loaders,
        ICollectionWriteHost host
    ) => new(Instance, owner, CascadeMode.Loaded, loaders, host: host);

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
        // Another owner's list, or another session's, is not this one's: the flush settles it.
        if (
            field is PersistentBag<TTarget> bag
            && ReferenceEquals(bag.Owner, visit.Owner)
            && visit.Loaders.HoldsManyToMany(index, bag.Loader)
            && bag.LacksSnapshot
        )
        {
            throw new InvalidOperationException(
                $"'{bag.Loader.OwnerType.FullName}' with identifier '{visit.Host!.OwnerKey.Identify(visit.Owner)}' cannot be made writable: its collection '{bag.Loader.Collection}' holds a replaced list, whose links in the join table the session does not know. "
                    + "Put back the list Torpor gave, the last one it read or wrote, or evict the entity and load it again."
            );
        }
    }

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId> { }
}
