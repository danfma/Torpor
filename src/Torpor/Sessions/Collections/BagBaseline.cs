using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// How the snapshot of a bag is composed: the members the database is known to hold, then the
/// unwritten ones, which no row holds (ADR-0032, Decision 5). The bag keeps the array and the count,
/// and composes the same order itself when it fills and when an unwritten member leaves it.
/// </summary>
internal static class BagBaseline<T>
    where T : class
{
    /// <summary>
    /// The snapshot of a loaded bag: its members the database holds, then <paramref name="unwritten"/>.
    /// </summary>
    public static T[] Compose(IList<T> items, T[]? unwritten)
    {
        if (unwritten is null)
        {
            return BagMembers<T>.Copy(items);
        }

        var baseline = new List<T>(items.Count);

        foreach (var item in items)
        {
            if (!BagMembers<T>.HoldsInstance(unwritten, item))
            {
                baseline.Add(item);
            }
        }

        baseline.AddRange(unwritten);

        return baseline.ToArray();
    }

    /// <summary>The unwritten members the session still does not write, in order; <see langword="null"/> when none.</summary>
    public static T[]? StillUnwritten(ReadOnlySpan<T> unwritten, CollectionLoader<T> loader)
    {
        List<T>? kept = null;

        foreach (var member in unwritten)
        {
            if (member is not null && loader.StandingOf(member) is EntityStanding.Untracked)
            {
                (kept ??= []).Add(member);
            }
        }

        return kept?.ToArray();
    }

    /// <summary>
    /// The members of <paramref name="members"/> that no row holds: not in the snapshot already, and
    /// untracked or tracked as new by the session; <see langword="null"/> when none.
    /// </summary>
    public static T[]? WithoutRow(
        IList<T>? members,
        ReadOnlySpan<T> seen,
        CollectionLoader<T> loader
    )
    {
        if (members is null)
        {
            return null;
        }

        List<T>? withoutRow = null;

        foreach (var member in members)
        {
            if (member is null)
            {
                continue;
            }

            var standing = loader.StandingOf(member);

            if (
                standing is EntityStanding.Untracked or EntityStanding.New
                && !BagMembers<T>.HoldsInstance(seen, member)
            )
            {
                (withoutRow ??= []).Add(member);
            }
        }

        return withoutRow?.ToArray();
    }
}
