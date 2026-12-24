using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Queries.Fragments;

/// <summary>
/// Composes the conditions of <see cref="SqlFragment.And"/>, <see cref="SqlFragment.Or"/> and
/// <see cref="SqlFragment.Where"/> (ADR-0042, Decision 3). Torpor does not parse SQL, so every
/// condition gets parentheses, except a group, which already has them.
/// </summary>
internal static class FragmentConditions
{
    public static SqlFragmentContent Group(ReadOnlySpan<SqlFragment> conditions, string separator)
    {
        var present = Present(conditions);

        if (present.Count == 0)
        {
            return SqlFragmentContent.Empty;
        }

        var parts = new List<object>();

        if (present.Count == 1)
        {
            if (present[0].IsGrouped)
            {
                return present[0];
            }

            Wrap(parts, present[0]);
        }
        else
        {
            parts.Add("(");
            Join(parts, present, separator);
            parts.Add(")");
        }

        return new SqlFragmentContent([.. parts], isGrouped: true);
    }

    public static SqlFragmentContent Where(ReadOnlySpan<SqlFragment> conditions)
    {
        var present = Present(conditions);

        if (present.Count == 0)
        {
            return SqlFragmentContent.Empty;
        }

        var parts = new List<object> { "WHERE " };

        Join(parts, present, " AND ");

        return new SqlFragmentContent([.. parts], isGrouped: false);
    }

    /// <summary>The conditions that are not empty; every one is read, so a <c>default</c> throws.</summary>
    private static List<SqlFragmentContent> Present(ReadOnlySpan<SqlFragment> conditions)
    {
        var present = new List<SqlFragmentContent>(conditions.Length);

        foreach (var condition in conditions)
        {
            var content = condition.Content;

            if (!content.IsEmpty)
            {
                present.Add(content);
            }
        }

        return present;
    }

    private static void Join(
        List<object> parts,
        List<SqlFragmentContent> conditions,
        string separator
    )
    {
        for (var index = 0; index < conditions.Count; index++)
        {
            if (index > 0)
            {
                parts.Add(separator);
            }

            Wrap(parts, conditions[index]);
        }
    }

    private static void Wrap(List<object> parts, SqlFragmentContent condition)
    {
        if (condition.IsGrouped)
        {
            parts.AddRange(condition.Parts);

            return;
        }

        parts.Add("(");
        parts.AddRange(condition.Parts);
        parts.Add(")");
    }
}
