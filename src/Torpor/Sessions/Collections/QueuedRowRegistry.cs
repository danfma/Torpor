using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Weakly indexes unloaded collections whose queues an eviction changes (those holding a member with
/// a database row, and the owning side of a many-to-many holding any member, ADR-0035) by child type
/// and by owner so eviction, owner detachment, and clear stay bounded without
/// rooting owners or replaced bags (ADR-0031, Decision 6).
/// </summary>
internal sealed class QueuedRowRegistry : IQueuedRowRegistry
{
    private const int InitialSweepThreshold = 64;
    private const int InitialOwnerPruneThreshold = 8;

    private readonly ConditionalWeakTable<IQueuedRowBag, WeakReference<IQueuedRowBag>> _handles =
        new();

    private readonly Dictionary<Type, HashSet<WeakReference<IQueuedRowBag>>> _byChildType = new();

    private readonly ConditionalWeakTable<object, OwnerBucket> _byOwner = new();

    private int _trackedSlots;
    private int _sweepThreshold = InitialSweepThreshold;

    /// <summary>Gets the number of currently live registered bags.</summary>
    public int Count
    {
        get
        {
            var live = 0;

            foreach (var bucket in _byChildType.Values)
            {
                foreach (var handle in bucket)
                {
                    if (handle.TryGetTarget(out _))
                    {
                        live++;
                    }
                }
            }

            return live;
        }
    }

    public void Track<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class
    {
        var handle = _handles.GetValue(bag, static target => new WeakReference<IQueuedRowBag>(
            target
        ));

        if (!BucketForChild(typeof(TChild)).Add(handle))
        {
            return;
        }

        var owned = _byOwner.GetValue(bag.Owner, static _ => new OwnerBucket());

        if (owned.Handles.Count >= owned.PruneThreshold)
        {
            owned.Handles.RemoveWhere(static candidate => !candidate.TryGetTarget(out _));
            owned.PruneThreshold = Math.Max(InitialOwnerPruneThreshold, owned.Handles.Count * 2);
        }

        owned.Handles.Add(handle);

        if (++_trackedSlots >= _sweepThreshold)
        {
            SweepDead();
        }
    }

    public void Untrack<TChild>(IQueuedRowBag<TChild> bag)
        where TChild : class
    {
        if (!_handles.TryGetValue(bag, out var handle))
        {
            return;
        }

        _handles.Remove(bag);

        if (RemoveFromChildBucket(typeof(TChild), handle))
        {
            _trackedSlots--;
        }

        if (_byOwner.TryGetValue(bag.Owner, out var owned))
        {
            owned.Handles.Remove(handle);

            if (owned.Handles.Count == 0)
            {
                _byOwner.Remove(bag.Owner);
            }
        }
    }

    /// <summary>
    /// Removes an evicted or flush-deleted entity from every live registered unloaded bag that may
    /// hold it: those of its type, and in a table-per-hierarchy those of each of its base types,
    /// whichever tracker reports it (ADR-0034, §4.1).
    /// </summary>
    public void RemoveEvicted<TEntity>(TEntity entity)
        where TEntity : class
    {
        for (
            var childType = entity.GetType();
            childType is not null;
            childType = childType.BaseType
        )
        {
            if (_byChildType.TryGetValue(childType, out var bucket))
            {
                RemoveFromBags(childType, bucket, entity);
            }
        }
    }

    private void RemoveFromBags(
        Type childType,
        HashSet<WeakReference<IQueuedRowBag>> bucket,
        object entity
    )
    {
        var count = bucket.Count;
        var snapshot = ArrayPool<WeakReference<IQueuedRowBag>>.Shared.Rent(count);

        try
        {
            bucket.CopyTo(snapshot);

            for (var index = 0; index < count; index++)
            {
                var handle = snapshot[index];

                if (!handle.TryGetTarget(out var bag))
                {
                    if (bucket.Remove(handle))
                    {
                        _trackedSlots--;
                    }

                    continue;
                }

                bag.RemoveEvictedWithRow(entity);
            }
        }
        finally
        {
            snapshot.AsSpan(0, count).Clear();
            ArrayPool<WeakReference<IQueuedRowBag>>.Shared.Return(snapshot, clearArray: false);
        }

        if (
            bucket.Count == 0
            && _byChildType.TryGetValue(childType, out var current)
            && ReferenceEquals(current, bucket)
        )
        {
            _byChildType.Remove(childType);
        }
    }

    /// <summary>
    /// Removes every live registered bag owned by <paramref name="owner"/> (including any replaced
    /// field no longer referenced by <paramref name="owner"/>) and marks each detached.
    /// </summary>
    public void DetachOwnedBy(object owner)
    {
        if (!_byOwner.TryGetValue(owner, out var owned))
        {
            return;
        }

        _byOwner.Remove(owner);

        foreach (var handle in owned.Handles)
        {
            if (!handle.TryGetTarget(out var bag))
            {
                continue;
            }

            _handles.Remove(bag);

            if (RemoveFromChildBucket(bag.ChildType, handle))
            {
                _trackedSlots--;
            }

            bag.DetachFromRegistry();
        }
    }

    /// <summary>Detaches every live registered bag and empties every bucket.</summary>
    public void Clear()
    {
        foreach (var bucket in _byChildType.Values)
        {
            foreach (var handle in bucket)
            {
                if (handle.TryGetTarget(out var bag))
                {
                    _handles.Remove(bag);
                    bag.DetachFromRegistry();
                }
            }
        }

        _byChildType.Clear();
        _byOwner.Clear();
        _trackedSlots = 0;
        _sweepThreshold = InitialSweepThreshold;
    }

    private void SweepDead()
    {
        var live = 0;
        List<Type>? emptyTypes = null;

        foreach (var (childType, bucket) in _byChildType)
        {
            bucket.RemoveWhere(static candidate => !candidate.TryGetTarget(out _));

            if (bucket.Count == 0)
            {
                (emptyTypes ??= []).Add(childType);
            }
            else
            {
                live += bucket.Count;
            }
        }

        if (emptyTypes is not null)
        {
            for (var index = 0; index < emptyTypes.Count; index++)
            {
                _byChildType.Remove(emptyTypes[index]);
            }
        }

        _trackedSlots = live;
        _sweepThreshold = Math.Max(InitialSweepThreshold, live * 2);
    }

    private HashSet<WeakReference<IQueuedRowBag>> BucketForChild(Type childType)
    {
        if (!_byChildType.TryGetValue(childType, out var bucket))
        {
            bucket = new HashSet<WeakReference<IQueuedRowBag>>();
            _byChildType.Add(childType, bucket);
        }

        return bucket;
    }

    private bool RemoveFromChildBucket(Type childType, WeakReference<IQueuedRowBag> handle)
    {
        if (!_byChildType.TryGetValue(childType, out var bucket) || !bucket.Remove(handle))
        {
            return false;
        }

        if (bucket.Count == 0)
        {
            _byChildType.Remove(childType);
        }

        return true;
    }

    private sealed class OwnerBucket
    {
        public HashSet<WeakReference<IQueuedRowBag>> Handles { get; } = new();

        public int PruneThreshold { get; set; } = InitialOwnerPruneThreshold;
    }
}
