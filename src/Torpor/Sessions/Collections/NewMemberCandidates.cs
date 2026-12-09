using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>Pure Persist candidates, without admission or loading.</summary>
internal ref struct NewMemberCandidates<TChild>(
    IList<TChild>? members,
    ICascadeMembers<TChild>? tracker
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

            if (tracker is null || tracker.StandingOf(member) == EntityStanding.Untracked)
            {
                return member;
            }
        }

        return null;
    }
}
