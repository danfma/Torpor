namespace Torpor.Sessions.Tracking;

/// <summary>
/// The walk over the writes of one call that the write executions drive: what a cursor of a flush
/// does, and what the cursor of any other source of writes does. Implemented by a struct and passed
/// as a type argument, so a walk stays a local value and each step stays a constrained call.
/// </summary>
internal interface IPendingWrites
{
    /// <summary>Finds the next pending write and marks it as being written.</summary>
    /// <returns>The write, or <c>default</c> when no write is left.</returns>
    PendingWrite Next();

    /// <summary>Tells whether a write is left after the last one found, without marking it.</summary>
    /// <returns><see langword="true"/> if <see cref="Next"/> would find another write.</returns>
    bool HasNext();

    /// <summary>
    /// Tells whether a write is left after the last one found whose affected rows must be checked
    /// (ADR-0019, Decision 6): an update or a delete. Nothing is marked.
    /// </summary>
    /// <returns><see langword="true"/> if <see cref="Next"/> would find such a write.</returns>
    bool HasCheckedWrite();
}
