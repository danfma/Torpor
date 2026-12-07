using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// One write a flush found: which entry, which statement and, for an update, which columns. A
/// tracker decides it once in <see cref="EntityTracker.NextWrite"/>; <see cref="EntityTracker.PrepareWrite"/>
/// only carries it out. The <c>default</c> value means there is no write.
/// </summary>
/// <remarks>
/// <see cref="PendingWriteCursor.Next"/> stamps the write with the tracker that produced it, so a
/// flush prepares it with that tracker even if the order of trackers changed since (a converter may
/// place a new tracker while the flush runs).
/// </remarks>
/// <param name="Index">The entry index.</param>
/// <param name="Kind">The statement to issue; <see cref="WriteKind.None"/> when there is no write.</param>
/// <param name="Changes">The changed columns of an update; empty for an insert.</param>
internal readonly record struct PendingWrite(int Index, WriteKind Kind, ColumnSet Changes)
{
    /// <summary>Gets the tracker that found this write and prepares it; unset before the cursor stamps it.</summary>
    public EntityTracker Tracker { get; init; } = null!;

    /// <summary>Gets a value indicating whether there is a write to issue.</summary>
    public bool Exists => Kind != WriteKind.None;
}
