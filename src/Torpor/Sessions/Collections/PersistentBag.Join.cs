using System.Collections.Generic;
using Torpor.Sessions.Joins;

namespace Torpor.Sessions.Collections;

/// <summary>What the bag of an owning many-to-many does with its queue (ADR-0035, Decision 2).</summary>
internal sealed partial class PersistentBag<T>
    where T : class
{
    /// <summary>Gets whether links of evicted targets wait to be written, which a load may hide.</summary>
    internal bool HasKeptLinks => _loader.CreatedJoin?.HasKept(this) == true;

    /// <summary>
    /// Gets whether this is a loaded list of an owning many-to-many with no snapshot of the join
    /// rows: a replaced one.
    /// </summary>
    internal bool LacksSnapshot =>
        !_detached
        && _items is not null
        && _loader.WritesJoin
        // An edge whose join was never asked for knows the rows of no list.
        && _loader.CreatedJoin?.HasSnapshot(this) != true;

    /// <summary>Throws what taking these rows would throw, before any bag of a fetch takes its own.</summary>
    internal void EnsureFillable(IList<T> rows) => _loader.CreatedJoin?.EnsureFillable(this, rows);

    // The eviction registry finds a bag that queues a member with a row, and every bag of an owning
    // many-to-many that queues anything: the link of a new target goes when it is evicted.
    private bool FoundByEviction(bool withRow) => withRow || _loader.WritesJoin;

    private void Arrived(T? item)
    {
        if (item is not null)
        {
            _loader.CreatedJoin?.Arrived(this, item);
        }
    }

    /// <summary>
    /// Tells whether a cascade must not take a member for a new one: it was added while its owner
    /// was read-only, or the join table already links it, though its instance was evicted.
    /// </summary>
    internal bool IsNotNew(T member) =>
        IsUnwritten(member) || _loader.CreatedJoin?.IsLinked(this, member) == true;

    private void RebaselineLinks(OwningJoin<T> join)
    {
        if (_items is null)
        {
            _queued?.MarkBaseline(_loader);
        }

        join.Rebaselined(this);
    }

    // Every queued link was written, so only what was added while read-only stays queued.
    private void KeepUnlinkedQueued(OwningJoin<T> join)
    {
        _queued?.KeepOnly((join, bag: this), static (state, member) =>
            state.join.IsUnwritten(state.bag, member)
        );

        if (_queued is { Count: 0 })
        {
            _queued = null;
        }
        else if (_queued is not null)
        {
            _loader.TrackQueuedWithRow(this);
        }

        join.Accepted(this);
    }

    // The link of a new target goes with it, for no row will hold it; the link of a target with a
    // row stays, by its identifier, while the instance leaves the bag.
    private void RemoveEvictedLink(OwningJoin<T> join, T member)
    {
        if (_detached || _items is not null || _queued is not { } queued)
        {
            return;
        }

        // A bag that does not queue the member has nothing to verify or drop.
        if (!queued.HoldsInstance(member))
        {
            return;
        }

        // Verified before the reference goes, so evicting cannot hide another tenant's member.
        _loader.EnsurePending([member]);

        if (!queued.Remove(member, out var hadRow, out var postBaseline))
        {
            return;
        }

        join.Departed(this, member);

        if (hadRow && postBaseline)
        {
            join.Keep(this, member);
        }

        if (queued.Count == 0)
        {
            _queued = null;
        }

        if (!join.HasKept(this) && (_queued is null || !_queued.HasAnyPostBaseline))
        {
            _modified = _holdsDomainMembers;
        }
    }
}
