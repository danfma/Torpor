using System;
using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The collection visit of an eviction (ADR-0031, Decision 2, items 3 and 4): each bag of this
/// session that an evicted entity holds is detached, and the members of a collection whose cascade
/// includes both <see cref="Cascade.Persist"/> and <see cref="Cascade.Remove"/> are evicted too,
/// recursively, as NHibernate cascades evict along <c>all</c>, together with the members the bag
/// was read with and that were removed from it since (its orphans). Only members in memory are
/// visited: an uninitialized bag is never loaded to find more.
/// </summary>
internal sealed class EntityEviction : ICollectionVisitor
{
    private const Cascade EvictCascade = Cascade.Persist | Cascade.Remove;

    private readonly EntityTrackers _trackers;
    private readonly List<object>? _queuedWithRowBags;
    private readonly bool _cascadesMembers;

    /// <param name="trackers">The session's trackers, where the members are found.</param>
    /// <param name="cascadesMembers">
    /// Whether the members of <c>Cascade.All</c> collections are evicted; <see langword="false"/> for
    /// <c>Clear</c>, which forgets every entry anyway and only needs the bags detached.
    /// </param>
    /// <param name="queuedWithRowBags">
    /// The session's registered unloaded bags whose queues hold members with rows, if any.
    /// </param>
    public EntityEviction(
        EntityTrackers trackers,
        bool cascadesMembers,
        List<object>? queuedWithRowBags = null
    )
    {
        _trackers = trackers;
        _cascadesMembers = cascadesMembers;
        _queuedWithRowBags = queuedWithRowBags;
    }

    /// <summary>Removes an evicted entity that had a row from every registered unloaded bag queue.</summary>
    /// <typeparam name="TEntity">The evicted entity type.</typeparam>
    /// <param name="entity">The evicted entity.</param>
    public void RemoveFromUnloadedQueues<TEntity>(TEntity entity)
        where TEntity : class
    {
        if (_queuedWithRowBags is not { Count: > 0 } bags)
        {
            return;
        }

        for (var index = bags.Count - 1; index >= 0; index--)
        {
            if (bags[index] is PersistentBag<TEntity> bag)
            {
                bag.RemoveEvictedWithRow(entity);
            }
        }
    }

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
}
