using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Walks the pending writes of one flush in flush order, across the trackers of a session: the
/// CPU-only core that the sync and async flushes share. A local value, so a flush allocates nothing
/// to walk its writes.
/// </summary>
/// <remarks>
/// <para>
/// The order is owned by <see cref="FlushOrder"/> (ADR-0007, Decision 4, which ADR-0024 prefixes with
/// the owner guards): every guard, then every insert, then every update, then the writes of join and
/// element rows, then every delete, each kind across the trackers in the direction the order gives it.
/// The join writes are the session's lists, not entries of the trackers (ADR-0035).
/// The cursor only navigates through it.
/// </para>
/// <para>
/// <see cref="Next"/> finds each write with <see cref="EntityTracker.NextWrite"/>, which marks it as
/// being written. <see cref="HasNext"/> looks ahead without marking, so the flush knows whether its
/// first write is its only one before it executes anything.
/// </para>
/// </remarks>
internal struct PendingWriteCursor : IPendingWrites
{
    private readonly FlushOrder _order;
    private readonly WriteKindSet _kinds;

    private int _step;
    private int _position;
    private int _nextEntry;

    /// <summary>Starts a walk that begins with the guard phase (ADR-0024).</summary>
    /// <param name="order">The order of the flush.</param>
    public PendingWriteCursor(FlushOrder order)
    {
        _order = order;
        _kinds = order.PossibleWrites;
    }

    private PendingWriteCursor(FlushOrder order, int step)
        : this(order) => _step = step;

    /// <summary>
    /// Starts a walk that skips the guard phase: for a flush whose cascade pass made no guard due, so a
    /// clean flush pays nothing for it.
    /// </summary>
    /// <param name="order">The order of the flush.</param>
    /// <returns>A cursor before the first insert.</returns>
    public static PendingWriteCursor WithoutGuards(FlushOrder order) =>
        new(order, FlushOrder.StepAfterGuards);

    /// <inheritdoc />
    public PendingWrite Next()
    {
        var walk = FlushOrder.WalkOf(_kinds);

        for (; _step < walk.Length; _step++)
        {
            var kind = walk[_step];

            // The join writes are flat lists of the session, not entries of its trackers.
            if (IsJoin(kind))
            {
                if (_order.Joins?.NextWrite(kind, _nextEntry) is { Exists: true } join)
                {
                    _nextEntry = join.Index + 1;

                    return join;
                }

                _nextEntry = 0;

                continue;
            }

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
        var walk = FlushOrder.WalkOf(_kinds);

        for (var step = _step; step < walk.Length; step++)
        {
            var kind = walk[step];

            if (IsJoin(kind))
            {
                if (
                    (!checkedOnly || kind.ChecksRows())
                    && _order.Joins?.HasWrite(kind, start) == true
                )
                {
                    return true;
                }

                start = 0;

                continue;
            }

            for (; position < _order.Count; position++)
            {
                var tracker = _order.TrackerAt(kind, position);

                if ((!checkedOnly || kind.ChecksRows()) && tracker.HasWrite(kind, start))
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

    /// <summary>
    /// Tells whether the session's join writes answer for a kind. A pattern, not a set lookup,
    /// because a clean flush asks it; a unit test keeps it equal to <see cref="WriteKindSet.JoinRows"/>.
    /// </summary>
    internal static bool IsJoin(WriteKind kind) =>
        kind is WriteKind.JoinDeleteByOwner or WriteKind.JoinDelete or WriteKind.JoinInsert;
}
