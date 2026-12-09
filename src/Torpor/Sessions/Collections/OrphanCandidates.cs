using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Pure tracked snapshot orphans. ADR-0024's future predicate for membership change of a loaded,
/// versioned owner belongs next to these candidate queries, consumed by both visitors.
/// </summary>
internal ref struct OrphanCandidates<TChild>
    where TChild : class
{
    private readonly ReadOnlySpan<TChild> _snapshot;
    private readonly HashSet<TChild>? _current;
    private readonly ICascadeMembers<TChild>? _tracker;
    private int _position;

    public OrphanCandidates(PersistentBag<TChild> bag, ICascadeMembers<TChild>? tracker)
    {
        _snapshot = bag.Snapshot();
        _tracker = tracker;

        _current =
            !_snapshot.IsEmpty && tracker is not null
                ? new HashSet<TChild>(bag.Members ?? [], ReferenceEqualityComparer.Instance)
                : null;
    }

    public TChild? Next()
    {
        if (_tracker is null || _current is null)
        {
            return null;
        }

        while (_position < _snapshot.Length)
        {
            var member = _snapshot[_position++];

            if (
                !_current.Contains(member)
                && _tracker.StandingOf(member) != EntityStanding.Untracked
            )
            {
                return member;
            }
        }

        return null;
    }
}
