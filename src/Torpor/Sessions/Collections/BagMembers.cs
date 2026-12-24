using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The questions a bag asks of its members, by instance and not by <c>Equals</c>, which an entity
/// may override.
/// </summary>
internal static class BagMembers<T>
    where T : class
{
    public static bool HoldsInstance(ReadOnlySpan<T> items, T candidate)
    {
        foreach (var item in items)
        {
            if (ReferenceEquals(item, candidate))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The members of <paramref name="items"/> that are not <paramref name="removed"/>; <see langword="null"/> when none.</summary>
    public static T[]? Without(ReadOnlySpan<T> items, T removed)
    {
        var kept = items.Length;

        foreach (var item in items)
        {
            if (ReferenceEquals(item, removed))
            {
                kept--;
            }
        }

        if (kept == 0)
        {
            return null;
        }

        var copy = new T[kept];
        var position = 0;

        foreach (var item in items)
        {
            if (!ReferenceEquals(item, removed))
            {
                copy[position++] = item;
            }
        }

        return copy;
    }

    /// <summary>The members of <paramref name="members"/> that <paramref name="rows"/> does not hold; <see langword="null"/> when none.</summary>
    public static T[]? NotIn(ReadOnlySpan<T> members, IList<T> rows)
    {
        List<T>? absent = null;

        foreach (var member in members)
        {
            if (!ContainsInstance(rows, member))
            {
                (absent ??= []).Add(member);
            }
        }

        return absent?.ToArray();
    }

    public static bool ContainsInstance(IList<T> items, T candidate)
    {
        foreach (var item in items)
        {
            if (ReferenceEquals(item, candidate))
            {
                return true;
            }
        }

        return false;
    }

    public static T[] Copy(ICollection<T> source)
    {
        // An empty collection, the usual one of a new owner, shares the empty array instead of
        // allocating a zero-length one per accepted owner.
        if (source.Count == 0)
        {
            return [];
        }

        var copy = new T[source.Count];

        source.CopyTo(copy, 0);

        return copy;
    }

    public static bool IsRowStanding(EntityStanding standing) =>
        standing is EntityStanding.Loaded or EntityStanding.Removed;
}
