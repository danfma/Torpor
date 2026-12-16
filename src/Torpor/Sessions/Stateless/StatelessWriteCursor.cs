using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Walks the elements of one call of a stateless session after the first, which the call already
/// holds. A local value, so a call allocates nothing to walk its writes.
/// </summary>
internal struct StatelessWriteCursor : IPendingWrites
{
    private readonly StatelessWrites _source;

    private int _next;

    /// <summary>Starts a walk after the first element of the source's current call.</summary>
    /// <param name="source">The source holding the call.</param>
    public StatelessWriteCursor(StatelessWrites source)
    {
        _source = source;
        _next = 1;
    }

    /// <inheritdoc />
    public PendingWrite Next() => HasNext() ? _source.WriteAt(_next++) : default;

    /// <inheritdoc />
    public readonly bool HasNext() => _next < _source.Count;

    /// <inheritdoc />
    public readonly bool HasCheckedWrite() => HasNext() && _source.Kind.ChecksRows();
}
