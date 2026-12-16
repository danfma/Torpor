namespace Torpor.Sessions.Writes;

/// <summary>
/// The walk over the writes of one call that the write executions drive: what a cursor of a flush
/// does, and what the cursor of any other source of writes does. Implemented by a struct and passed
/// as a type argument, so a walk stays a local value and each step stays a constrained call. It
/// holds what an execution calls and nothing else: a cursor's look-ahead belongs to the cursor.
/// </summary>
internal interface IPendingWrites
{
    /// <summary>
    /// Advances to the next write. A source that keeps state about its pending writes (the entries of
    /// a flush) marks the one it returns as being written; a source that keeps none only moves on.
    /// </summary>
    /// <returns>The write, or <c>default</c> when no write is left.</returns>
    PendingWrite Next();
}
