using System;

namespace Torpor.Sessions.Queries.Fragments;

/// <summary>
/// What a <see cref="SqlFragment"/> holds, immutable and flat: each part is a literal
/// <see cref="string"/> or a <see cref="FragmentHole"/>, so joining fragments copies parts and
/// splicing one walks them, with no recursion an end user could deepen (ADR-0042, Decision 2).
/// </summary>
/// <param name="parts">The parts, never changed after this call.</param>
/// <param name="isGrouped">Whether the parts are a condition already wrapped in parentheses.</param>
internal sealed class SqlFragmentContent(object[] parts, bool isGrouped)
{
    /// <summary>Gets the content of <see cref="SqlFragment.Empty"/>.</summary>
    public static SqlFragmentContent Empty { get; } = new([], isGrouped: false);

    public ReadOnlySpan<object> Parts => parts;

    public bool IsGrouped => isGrouped;

    public bool IsEmpty => parts.Length == 0;
}
