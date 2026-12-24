using System;
using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The collection visit of an eviction (ADR-0031, Decision 2, items 3 and 4): each bag of this
/// session that an evicted entity holds is detached (the element lists of a <c>Clear</c> excepted,
/// see below), and the members of a collection whose cascade
/// includes both <see cref="Cascade.Persist"/> and <see cref="Cascade.Remove"/> are evicted too,
/// recursively, as NHibernate cascades evict along <c>all</c>, together with the members the bag
/// was read with and that were removed from it since (its orphans). Only members in memory are
/// visited: an uninitialized bag is never loaded to find more. For <c>Clear</c> the visit leaves
/// element lists alone: they are detached by the <c>SessionCleared</c> call that
/// <c>EntityTracker.Clear</c> makes on the loaders, so the visit must not be used without that call.
/// </summary>
internal sealed class EntityEviction : ICollectionVisitor
{
    private const Cascade EvictCascade = Cascade.Persist | Cascade.Remove;

    private readonly EntityTrackers _trackers;
    private readonly IQueuedRowRegistry? _queuedRows;
    private readonly bool _cascadesMembers;

    /// <param name="trackers">The session's trackers, where the members are found.</param>
    /// <param name="cascadesMembers">
    /// Whether the members of <c>Cascade.All</c> collections are evicted; <see langword="false"/> for
    /// <c>Clear</c>, which forgets every entry anyway and only needs the bags detached: this visit
    /// detaches the collection and many-to-many bags, and <c>SessionCleared</c> on the loaders, which
    /// the caller must call, detaches the element lists.
    /// </param>
    /// <param name="queuedRows">
    /// The session's registry of unloaded bags whose queues hold members with rows, if any.
    /// </param>
    public EntityEviction(
        EntityTrackers trackers,
        bool cascadesMembers,
        IQueuedRowRegistry? queuedRows = null
    )
    {
        _trackers = trackers;
        _cascadesMembers = cascadesMembers;
        _queuedRows = queuedRows;
    }

    /// <summary>Detaches and unregisters every queued-with-row bag owned by <paramref name="owner"/>.</summary>
    /// <param name="owner">The evicted owner.</param>
    public void DetachOwnedQueues(object owner) => _queuedRows?.DetachOwnedBy(owner);

    /// <summary>Removes an evicted entity from every registered unloaded bag queue of its type.</summary>
    /// <typeparam name="TEntity">The evicted entity type.</typeparam>
    /// <param name="entity">The evicted entity.</param>
    public void RemoveFromUnloadedQueues<TEntity>(TEntity entity)
        where TEntity : class => _queuedRows?.RemoveEvicted(entity);

    /// <summary>Gets the value an evicted entity hands its collection fields to.</summary>
    /// <param name="owner">The evicted entity.</param>
    /// <param name="loaders">The session's loaders of the entity's collections.</param>
    /// <returns>The visit of the entity.</returns>
    public CollectionCascade Enter(object owner, ICollectionLoaders loaders) =>
        new(this, owner, CascadeMode.Loaded, loaders);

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
        var loader = visit.Loaders.Collection<TChild>(index);
        IList<TChild>? members = field;
        PersistentBag<TChild>? own = null;

        if (field is PersistentBag<TChild> bag)
        {
            // Only this session's bag is let go; another session's is not this session's to touch.
            if (ReferenceEquals(bag.Loader, loader))
            {
                bag.Detach();
                own = bag;
            }

            members = bag.Members;
        }

        if (
            !_cascadesMembers
            || (loader.Cascade & EvictCascade) != EvictCascade
            || _trackers.ExistingFor<TChild>() is not { } tracker
        )
        {
            return;
        }

        // By index: evicting a member never changes its owner's list.
        if (members is not null)
        {
            for (var position = 0; position < members.Count; position++)
            {
                if (members[position] is { } member)
                {
                    tracker.Evict(member, this);
                }
            }
        }

        // The rows the bag was read with: a member removed from it since is an orphan whose
        // delete, and whose link to this owner, are pending changes of the evicted aggregate.
        if (own is not null)
        {
            foreach (var row in own.Snapshot())
            {
                tracker.Evict(row, this);
            }
        }
    }

    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class =>
        // A many-to-many cascades no evict.
        visit.DetachManyToMany(index, field);

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        // A Clear forgets the lists of every owner at once, in the loaders, not one by one here.
        if (_cascadesMembers)
        {
            UntrackedOwnerCollections.Instance.VisitElement(in visit, index, ref field, ownerId);
        }
    }
}
