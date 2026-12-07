using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The order a session keeps its trackers in for a flush: by <see cref="EntityTracker.FlushRank"/>,
/// and by creation within a rank (ADR-0007, Decision 4).
/// </summary>
internal static class FlushSequence
{
    /// <summary>Places a tracker after every tracker of the same or a lower rank.</summary>
    /// <param name="sequence">The trackers, in flush order.</param>
    /// <param name="tracker">The new tracker.</param>
    public static void Place(List<EntityTracker> sequence, EntityTracker tracker)
    {
        var position = sequence.Count;

        while (position > 0 && sequence[position - 1].FlushRank > tracker.FlushRank)
        {
            position--;
        }

        sequence.Insert(position, tracker);
    }
}
