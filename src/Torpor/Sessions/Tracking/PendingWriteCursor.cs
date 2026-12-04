using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Walks the pending writes of one flush in flush order, across the trackers of a session: the
/// CPU-only core that the sync and async flushes share. A local value, so a flush allocates nothing
/// to walk its writes.
/// </summary>
/// <remarks>
/// <see cref="Next"/> finds each write with <see cref="EntityTracker.NextWrite"/>, which marks it as
/// being written. <see cref="HasNext"/> looks ahead without marking, so the flush knows whether its
/// first write is its only one before it executes anything.
/// </remarks>
internal struct PendingWriteCursor
{
    private readonly List<EntityTracker> _trackers;

    private int _trackerIndex;
    private int _nextEntry;

    public PendingWriteCursor(List<EntityTracker> trackers) => _trackers = trackers;

    /// <summary>Gets the tracker of the write <see cref="Next"/> returned last.</summary>
    public readonly EntityTracker Tracker => _trackers[_trackerIndex];

    /// <summary>Finds the next pending write and marks it as being written.</summary>
    /// <returns>The write, or <c>default</c> when no write is left.</returns>
    public PendingWrite Next()
    {
        for (; _trackerIndex < _trackers.Count; _trackerIndex++)
        {
            var write = _trackers[_trackerIndex].NextWrite(_nextEntry);

            if (write.Exists)
            {
                _nextEntry = write.Index + 1;

                return write;
            }

            _nextEntry = 0;
        }

        return default;
    }

    /// <summary>Tells whether a write is left after the last one found, without marking it.</summary>
    /// <returns><see langword="true"/> if <see cref="Next"/> would find another write.</returns>
    public readonly bool HasNext()
    {
        var start = _nextEntry;

        for (var index = _trackerIndex; index < _trackers.Count; index++)
        {
            if (_trackers[index].HasWrite(start))
            {
                return true;
            }

            start = 0;
        }

        return false;
    }
}
