using Torpor.Sql;

namespace Torpor.Sessions.Writes;

/// <summary>
/// One write a source found: which element, which statement and, for an update, which columns. The
/// source decides it once, when it finds the write (a flush's tracker, in its <c>NextWrite</c>);
/// <see cref="WriteSource.PrepareWrite"/> only carries it out. The <c>default</c> value means there
/// is no write.
/// </summary>
/// <remarks>
/// The write carries the source that produced it, so a flush prepares it with that source even if
/// the order of trackers changed since (a converter may place a new tracker while the flush runs).
/// </remarks>
/// <param name="Source">The source that found this write and prepares it.</param>
/// <param name="Index">The position of the write in its source: the entry index of a tracker.</param>
/// <param name="Kind">The statement to issue; <see cref="WriteKind.None"/> when there is no write.</param>
/// <param name="Changes">The changed columns of an update; empty for an insert.</param>
internal readonly record struct PendingWrite(
    WriteSource Source,
    int Index,
    WriteKind Kind,
    ColumnSet Changes
)
{
    /// <summary>Gets a value indicating whether there is a write to issue.</summary>
    public bool Exists => Kind != WriteKind.None;
}
