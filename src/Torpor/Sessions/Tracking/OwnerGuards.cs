using System;
using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The owner guards of one entity type (ADR-0024, Decision 3): which loaded entries have a
/// version-only update due, which one the flush is writing, and how the same owner's column update
/// after it is written. The flag and its count live in the <see cref="EntityEntryTable{TEntity, TId, TSnapshot}"/>,
/// which clears them when an entry is marked loaded or forgotten; this component is the one place
/// that reads and moves them, so the tracker holds no guard rule of its own.
/// </summary>
/// <remarks>
/// An entry can have two pending writes in one flush: its guard (counted by
/// <see cref="PendingWritesOf"/>) and its state's write (an update), which the tracker counts as it
/// always did. Both settle together on acceptance or on rejection.
/// </remarks>
internal sealed class OwnerGuards<TEntity, TId, TSnapshot>(
    EntityEntryTable<TEntity, TId, TSnapshot> entries
)
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    /// <summary>Gets whether any entry has a guard due or being written: a tracker with none is skipped by the guard step.</summary>
    public bool AnyDue => entries.VersionDueCount > 0;

    /// <summary>Tells whether an entry has a guard to send: it is loaded (a removed owner never guards) and its guard is due.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="state">The entry's state.</param>
    /// <returns><see langword="true"/> if the flush sends the entry's guard.</returns>
    public bool NeedsGuard(int index, EntryState state) =>
        state == EntryState.Loaded && entries.VersionDueAt(index) == VersionDue.Due;

    /// <summary>Tells whether the flush found the entry's guard and is writing it.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns><see langword="true"/> between the guard being found and the flush being accepted or rejected.</returns>
    public bool IsWriting(int index) => entries.VersionDueAt(index) == VersionDue.Writing;

    /// <summary>Makes the guard of a loaded entry due, unless the flush is already writing it.</summary>
    /// <param name="index">The entry index.</param>
    public void MarkDue(int index)
    {
        if (!IsWriting(index))
        {
            entries.SetVersionDue(index, VersionDue.Due);
        }
    }

    /// <summary>Marks the guard of an entry as being written.</summary>
    /// <param name="index">The entry index.</param>
    public void StartWriting(int index) => entries.SetVersionDue(index, VersionDue.Writing);

    /// <summary>
    /// How an update of the entry writes the version: an owner whose guard was sent in this flush
    /// already wrote it in this transaction and holds its row lock, so the update neither assigns nor checks it.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The mode the update is bound and rendered with.</returns>
    public VersionWrite VersionWriteOf(int index) =>
        IsWriting(index) ? VersionWrite.AlreadyWritten : VersionWrite.Checked;

    /// <summary>The pending writes the entry's guard adds to the entry's own: one while it is being written, none otherwise.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>0 or 1.</returns>
    public int PendingWritesOf(int index) => IsWriting(index) ? 1 : 0;

    /// <summary>
    /// Tells whether the entry's guard returns a version that the flush needs before it is accepted:
    /// a guard-only entry of a generated-version type stays loaded, so its state alone would not say so.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns><see langword="true"/> while the guard is being written.</returns>
    public bool RequiresReturnedVersion(int index) => IsWriting(index);

    /// <summary>
    /// Forgets a guard when its flush failed, whether it was being written or only due (a failure can
    /// come before the guard phase, or stop it before the later guards are found). Nothing stays due: the
    /// cascade pass of the next flush recomputes the guards from the collections, which are still modified.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns><see langword="true"/> only if the guard was being written, so a pending write is released.</returns>
    public bool Reject(int index)
    {
        var wasWriting = IsWriting(index);

        entries.SetVersionDue(index, VersionDue.None);

        return wasWriting;
    }
}
