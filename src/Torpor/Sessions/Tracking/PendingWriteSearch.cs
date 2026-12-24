using System;
using System.Diagnostics;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Which entries of a tracker's table need a write of each kind of its entity's rows. It marks
/// nothing and keeps no state: the tracker marks what it finds.
/// </summary>
internal static class PendingWriteSearch<TEntity, TId, TSnapshot, TPersistence>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
{
    /// <summary>
    /// Finds the next entry that needs a write of a kind of the entity's rows other than an update,
    /// which <see cref="FindUpdate"/> finds. A kind no entry can need is not scanned for.
    /// </summary>
    public static bool Find(
        WriteSource source,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        OwnerGuards<TEntity, TId, TSnapshot> guards,
        WriteKind kind,
        int start,
        out PendingWrite write
    )
    {
        if (MayNeed(kind, entries, guards))
        {
            for (var index = start; index < entries.Count; index++)
            {
                if (NeedsWrite(source, entries, guards, kind, index, out write))
                {
                    return true;
                }
            }
        }

        write = default;

        return false;
    }

    /// <summary>
    /// Whether a step of the flush cursor can find a write here: the insert and delete steps skip a
    /// tracker with no new or removed entry, which the entry table counts on every state change, so
    /// a clean flush scans the entries once, for the updates (benchmark note 0013).
    /// </summary>
    private static bool MayNeed(
        WriteKind kind,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        OwnerGuards<TEntity, TId, TSnapshot> guards
    ) =>
        kind switch
        {
            WriteKind.Insert => entries.NewCount > 0,
            WriteKind.Delete => entries.RemovedCount > 0,
            WriteKind.VersionOnly => guards.AnyDue,
            WriteKind.Update => true,
            _ => false,
        };

    /// <summary>
    /// Finds the next dirty loaded entry without dispatching on write kind or calling
    /// <c>IsReadOnly</c> per entry in the writable-only case. The two-loop split is intentional
    /// to avoid a per-entry <c>IsReadOnly</c> check while <c>ReadOnlyCount == 0</c>, checking
    /// <c>ReadOnlyCount != 0</c> after <c>Changes</c> to switch to the checked loop if user code
    /// calls <c>SetReadOnly</c> re-entrantly (ADR-0032).
    /// </summary>
    public static bool FindUpdate(
        WriteSource source,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        int start,
        out PendingWrite write
    )
    {
        var count = entries.Count;

        if (entries.ReadOnlyCount == 0)
        {
            for (var index = start; index < count; index++)
            {
                if (entries.StateAt(index) != EntryState.Loaded)
                {
                    continue;
                }

                var changes = TPersistence.Changes(
                    entries.EntityAt(index),
                    in entries.SnapshotAt(index)
                );

                // A mapped getter may call SetReadOnly re-entrantly (ADR-0032): re-check this
                // entry and continue subsequent entries on the read-only-checked loop.
                if (entries.ReadOnlyCount != 0)
                {
                    if (!entries.IsReadOnly(index) && !changes.IsEmpty)
                    {
                        write = new PendingWrite(source, index, WriteKind.Update, changes);

                        return true;
                    }

                    start = index + 1;

                    break;
                }

                if (!changes.IsEmpty)
                {
                    write = new PendingWrite(source, index, WriteKind.Update, changes);

                    return true;
                }
            }

            if (entries.ReadOnlyCount == 0)
            {
                write = default;

                return false;
            }
        }

        for (var index = start; index < count; index++)
        {
            if (entries.StateAt(index) != EntryState.Loaded || entries.IsReadOnly(index))
            {
                continue;
            }

            var changes = TPersistence.Changes(
                entries.EntityAt(index),
                in entries.SnapshotAt(index)
            );

            // A mapped getter may call SetReadOnly on this entry re-entrantly (ADR-0032).
            if (!entries.IsReadOnly(index) && !changes.IsEmpty)
            {
                write = new PendingWrite(source, index, WriteKind.Update, changes);

                return true;
            }
        }

        write = default;

        return false;
    }

    /// <summary>
    /// Decides whether an entry needs a write of a non-update kind, without marking it: the one
    /// decision behind both <see cref="EntityTracker.NextWrite"/> and the lookahead of <see cref="EntityTracker.HasWrite"/>, so
    /// they cannot diverge. Updates use <see cref="FindUpdate"/> directly.
    /// </summary>
    private static bool NeedsWrite(
        WriteSource source,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        OwnerGuards<TEntity, TId, TSnapshot> guards,
        WriteKind kind,
        int index,
        out PendingWrite write
    )
    {
        Debug.Assert(kind != WriteKind.Update);

        var state = entries.StateAt(index);

        switch (kind)
        {
            case WriteKind.Insert when state == EntryState.New:
                write = new PendingWrite(source, index, WriteKind.Insert, default);

                return true;
            case WriteKind.Delete when state == EntryState.Removed:
                write = new PendingWrite(source, index, WriteKind.Delete, default);

                return true;
            case WriteKind.VersionOnly when guards.NeedsGuard(index, state):
                write = new PendingWrite(source, index, WriteKind.VersionOnly, default);

                return true;
            default:
                write = default;

                return false;
        }
    }
}
