using System;
using System.Collections.Generic;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>Pure, in-memory queries shared by cascade execution and write inspection.</summary>
internal ref struct CollectionWriteCandidates<TChild>
    where TChild : class
{
    private readonly IList<TChild>? _members;
    private readonly ReadOnlySpan<TChild> _snapshot;
    private readonly HashSet<TChild>? _current;
    private readonly ICascadeMembers<TChild>? _tracker;
    private int _position;

    private CollectionWriteCandidates(IList<TChild>? members, ICascadeMembers<TChild>? tracker)
    {
        _members = members;
        _tracker = tracker;
    }

    private CollectionWriteCandidates(PersistentBag<TChild> bag, ICascadeMembers<TChild>? tracker)
    {
        _snapshot = bag.Snapshot();
        _tracker = tracker;

        _current =
            _snapshot.IsEmpty || tracker is null
                ? null
                : new HashSet<TChild>(bag.Members ?? [], ReferenceEqualityComparer.Instance);
    }

    /// <summary>Returns the next candidate without admitting, deleting or loading anything.</summary>
    public TChild? Next()
    {
        if (_members is { } members)
        {
            while (_position < members.Count)
            {
                var member = members[_position++];

                if (_tracker is null || _tracker.StandingOf(member) == EntityStanding.Untracked)
                {
                    return member;
                }
            }

            return null;
        }

        if (_current is null || _tracker is null)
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

    public static CollectionWriteCandidates<TChild> NewMembers(
        IList<TChild>? members,
        ICascadeMembers<TChild>? tracker
    ) => new(members, tracker);

    public static CollectionWriteCandidates<TChild> Orphans(
        PersistentBag<TChild> bag,
        ICascadeMembers<TChild>? tracker
    ) => new(bag, tracker);
}
