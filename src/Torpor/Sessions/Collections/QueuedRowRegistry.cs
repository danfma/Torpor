using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Indexes unloaded collections whose queues hold at least one member with a database row by child
/// type and by owner so eviction, owner detachment, and clear stay bounded (ADR-0031, Decision 6).
/// </summary>
internal sealed class QueuedRowRegistry : IQueuedRowRegistry
{
    private readonly Dictionary<Type, HashSet<IQueuedRowBag>> _byChildType = new();

    private readonly Dictionary<object, HashSet<IQueuedRowBag>> _byOwner = new(
        ReferenceEqualityComparer.Instance
    );

    private int _count;

    /// <summary>Gets the number of registered bags.</summary>
    public int Count => _count;

    public void Track<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class
    {
        var byChild = BucketFor(_byChildType, typeof(TChild));

        if (!byChild.Add(bag))
        {
            return;
        }

        BucketFor(_byOwner, bag.Owner).Add(bag);
        _count++;
    }

    public void Untrack<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class
    {
        if (!RemoveFromChildBucket(typeof(TChild), bag))
        {
            return;
        }

        RemoveFromOwnerBucket(bag.Owner, bag);
        _count--;
    }

    /// <summary>Removes an evicted entity from every registered unloaded bag of its type.</summary>
    public void RemoveEvicted<TEntity>(TEntity entity)
        where TEntity : class
    {
        if (!_byChildType.TryGetValue(typeof(TEntity), out var bags) || bags.Count == 0)
        {
            return;
        }

        var snapshot = new IQueuedRowBag[bags.Count];

        bags.CopyTo(snapshot);

        for (var index = 0; index < snapshot.Length; index++)
        {
            ((IQueuedRowBag<TEntity>)snapshot[index]).RemoveEvictedWithRow(entity);
        }
    }

    /// <summary>
    /// Removes every registered bag owned by <paramref name="owner"/> (including any replaced
    /// field no longer referenced by <paramref name="owner"/>) and marks each detached.
    /// </summary>
    public void DetachOwnedBy(object owner) => RemoveOwnedBy(owner, detach: true);

    /// <summary>
    /// Removes every registered bag owned by <paramref name="owner"/> (including any replaced
    /// field no longer referenced by <paramref name="owner"/>) without setting detached, for
    /// accepted owner deletes and forgotten new owners.
    /// </summary>
    public void UntrackOwnedBy(object owner) => RemoveOwnedBy(owner, detach: false);

    // The registry itself holds no entity table; Session answers from its trackers.
    bool IQueuedRowRegistry.IsTrackedOwner(object owner) => true;

    private void RemoveOwnedBy(object owner, bool detach)
    {
        if (!_byOwner.Remove(owner, out var owned))
        {
            return;
        }

        foreach (var bag in owned)
        {
            if (RemoveFromChildBucket(bag.ChildType, bag))
            {
                _count--;
            }

            if (detach)
            {
                bag.DetachFromRegistry();
            }
        }
    }

    /// <summary>Detaches every registered bag and empties every bucket in O(entries).</summary>
    public void Clear()
    {
        foreach (var bucket in _byOwner.Values)
        {
            foreach (var bag in bucket)
            {
                bag.DetachFromRegistry();
            }
        }

        _byChildType.Clear();
        _byOwner.Clear();
        _count = 0;
    }

    private bool RemoveFromChildBucket(Type childType, IQueuedRowBag bag)
    {
        if (!_byChildType.TryGetValue(childType, out var bucket) || !bucket.Remove(bag))
        {
            return false;
        }

        if (bucket.Count == 0)
        {
            _byChildType.Remove(childType);
        }

        return true;
    }

    private void RemoveFromOwnerBucket(object owner, IQueuedRowBag bag)
    {
        if (!_byOwner.TryGetValue(owner, out var bucket))
        {
            return;
        }

        bucket.Remove(bag);

        if (bucket.Count == 0)
        {
            _byOwner.Remove(owner);
        }
    }

    private static HashSet<IQueuedRowBag> BucketFor<TKey>(
        Dictionary<TKey, HashSet<IQueuedRowBag>> map,
        TKey key
    )
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var bucket))
        {
            bucket = new HashSet<IQueuedRowBag>(ReferenceEqualityComparer.Instance);
            map.Add(key, bucket);
        }

        return bucket;
    }
}
