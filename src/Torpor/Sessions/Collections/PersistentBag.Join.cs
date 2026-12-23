using System.Collections.Generic;
using Torpor.Sessions.Joins;

namespace Torpor.Sessions.Collections;

/// <summary>What the bag of an owning many-to-many does with its queue (ADR-0035, Decision 2).</summary>
internal sealed partial class PersistentBag<T>
    where T : class
{
    /// <summary>Gets whether links of evicted targets wait to be written, which a load may hide.</summary>
    internal bool HasKeptLinks => _loader.CreatedJoin?.HasKept(this) == true;

    /// <summary>Throws what taking these rows would throw, before any bag of a fetch takes its own.</summary>
    internal void EnsureFillable(IList<T> rows) => _loader.CreatedJoin?.EnsureFillable(this, rows);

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

        // Verified before the reference goes, so evicting cannot hide another tenant's member.
        _loader.EnsurePending([member]);

        if (!queued.Remove(member, out var hadRow, out var postBaseline))
        {
            return;
        }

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
