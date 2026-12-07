using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Walks the pending writes of one flush in flush order, across the trackers of a session: the
/// CPU-only core that the sync and async flushes share. A local value, so a flush allocates nothing
/// to walk its writes.
/// </summary>
/// <remarks>
/// <para>
/// The order is every insert, then every update, then every delete (ADR-0007, Decision 4). Inserts
/// and updates walk the trackers in flush order (lower <see cref="EntityTracker.FlushRank"/> first);
/// deletes walk them backwards, so what others depend on is deleted last.
/// </para>
/// <para>
/// <see cref="Next"/> finds each write with <see cref="EntityTracker.NextWrite"/>, which marks it as
/// being written. <see cref="HasNext"/> looks ahead without marking, so the flush knows whether its
/// first write is its only one before it executes anything.
/// </para>
/// </remarks>
internal struct PendingWriteCursor
{
    private readonly List<EntityTracker> _trackers;

    private WriteKind _kind;
    private int _position;
    private int _nextEntry;

    public PendingWriteCursor(List<EntityTracker> trackers)
    {
        _trackers = trackers;
        _kind = WriteKind.Insert;
    }

    /// <summary>Gets the tracker of the write <see cref="Next"/> returned last.</summary>
    public readonly EntityTracker Tracker => TrackerAt(_kind, _position);

    /// <summary>Finds the next pending write and marks it as being written.</summary>
    /// <returns>The write, or <c>default</c> when no write is left.</returns>
    public PendingWrite Next()
    {
        for (; _kind <= WriteKind.Delete; _kind++)
        {
            for (; _position < _trackers.Count; _position++)
            {
                var write = TrackerAt(_kind, _position).NextWrite(_kind, _nextEntry);

                if (write.Exists)
                {
                    _nextEntry = write.Index + 1;

                    return write;
                }

                _nextEntry = 0;
            }

            _position = 0;
            _nextEntry = 0;
        }

        return default;
    }

    /// <summary>Tells whether a write is left after the last one found, without marking it.</summary>
    /// <returns><see langword="true"/> if <see cref="Next"/> would find another write.</returns>
    public readonly bool HasNext()
    {
        var start = _nextEntry;
        var position = _position;

        for (var kind = _kind; kind <= WriteKind.Delete; kind++)
        {
            for (; position < _trackers.Count; position++)
            {
                if (TrackerAt(kind, position).HasWrite(kind, start))
                {
                    return true;
                }

                start = 0;
            }

            position = 0;
            start = 0;
        }

        return false;
    }

    private readonly EntityTracker TrackerAt(WriteKind kind, int position) =>
        _trackers[kind == WriteKind.Delete ? _trackers.Count - 1 - position : position];
}
