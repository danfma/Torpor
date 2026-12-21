using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Pure Persist candidates, without admission or loading: the members the session does not track,
/// except those the bag holds as unwritten since its owner's promotion (ADR-0032, Decision 5).
/// </summary>
internal ref struct NewMemberCandidates<TChild>(
    IList<TChild>? members,
    ICascadeMembers<TChild>? tracker,
    PersistentBag<TChild>? bag
)
    where TChild : class
{
    private int _position;

    public TChild? Next()
    {
        if (members is null)
        {
            return null;
        }

        while (_position < members.Count)
        {
            var member = members[_position++];

            if (
                (tracker is null || tracker.StandingOf(member) == EntityStanding.Untracked)
                && bag?.IsUnwritten(member) != true
                && bag?.IsEvictedQueuedWithRow(member) != true
            )
            {
                return member;
            }
        }

        return null;
    }
}
