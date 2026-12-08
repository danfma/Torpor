namespace Torpor.Sessions.Tracking;

/// <summary>
/// Walks the pending writes of one flush in flush order, across the trackers of a session: the
/// CPU-only core that the sync and async flushes share. A local value, so a flush allocates nothing
/// to walk its writes.
/// </summary>
/// <remarks>
/// <para>
/// The order is owned by <see cref="FlushOrder"/> (ADR-0007, Decision 4): every insert, then every
/// update, then every delete, each kind across the trackers in the direction the order gives it.
/// The cursor only navigates through it.
/// </para>
/// <para>
/// <see cref="Next"/> finds each write with <see cref="EntityTracker.NextWrite"/>, which marks it as
/// being written. <see cref="HasNext"/> looks ahead without marking, so the flush knows whether its
/// first write is its only one before it executes anything.
/// </para>
/// </remarks>
internal struct PendingWriteCursor
{
    private readonly FlushOrder _order;

    private int _step;
    private int _position;
    private int _nextEntry;

    public PendingWriteCursor(FlushOrder order) => _order = order;

    /// <summary>Finds the next pending write and marks it as being written.</summary>
    /// <returns>The write, or <c>default</c> when no write is left.</returns>
    public PendingWrite Next()
    {
        for (; _step < FlushOrder.KindCount; _step++)
        {
            var kind = FlushOrder.KindAt(_step);

            for (; _position < _order.Count; _position++)
            {
                var write = _order.TrackerAt(kind, _position).NextWrite(kind, _nextEntry);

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
    public readonly bool HasNext() => HasWrite(checkedOnly: false);

    /// <summary>
    /// Tells whether a write is left after the last one found whose affected rows must be checked
    /// (ADR-0019, Decision 6): an update or a delete. Nothing is marked.
    /// </summary>
    /// <returns><see langword="true"/> if <see cref="Next"/> would find such a write.</returns>
    public readonly bool HasCheckedWrite() => HasWrite(checkedOnly: true);

    private readonly bool HasWrite(bool checkedOnly)
    {
        var start = _nextEntry;
        var position = _position;

        for (var step = _step; step < FlushOrder.KindCount; step++)
        {
            var kind = FlushOrder.KindAt(step);

            for (; position < _order.Count; position++)
            {
                var tracker = _order.TrackerAt(kind, position);

                if (
                    (!checkedOnly || EntityTracker.ChecksRows(kind))
                    && tracker.HasWrite(kind, start)
                )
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
}
