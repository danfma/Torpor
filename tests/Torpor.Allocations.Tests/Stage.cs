namespace Torpor.Allocations.Tests;

/// <summary>How far a session has gone through a flush, before the step the report measures.</summary>
internal enum Stage
{
    /// <summary>Nothing added: the entities are built and waiting.</summary>
    Empty,

    /// <summary>The entities are added (or, for an update, loaded and changed).</summary>
    Added,

    /// <summary>The flush has begun and the collection cascade pass has run.</summary>
    Cascaded,

    /// <summary>Every pending write is found and kept in an array.</summary>
    Planned,

    /// <summary>The write step ran: the writes are sent and wait to be accepted.</summary>
    Written,
}
