using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The entities of one type tracked by a session: an identity map from identifier to entry index,
/// plus the entities, their snapshots, states and identifiers in parallel contiguous arrays, so a
/// flush walks memory in order. A deleted or evicted entry is only forgotten (<see cref="Forget"/>):
/// it keeps its slot, so an index stays valid until <see cref="Compact"/> removes the forgotten
/// slots, which the tracker runs only where no index is held: outside a flush and outside a
/// statement (ADR-0031, Decision 6).
/// </summary>
/// <remarks>Not thread-safe, like the session that owns it.</remarks>
internal sealed class EntityEntryTable<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    private const int InitialCapacity = 4;

    /// <summary>The fewest forgotten slots worth a compaction (ADR-0031, Decision 6).</summary>
    private const int MinimumForgottenToCompact = 16;

    private readonly Dictionary<TId, int> _identityMap = [];

    private TEntity[] _entities = [];
    private TSnapshot[] _snapshots = [];
    private EntryState[] _states = [];
    private TId[] _ids = [];
    private bool[] _unseen = [];
    private VersionDue[] _versionDue = [];
    private int _count;
    private int _newCount;
    private int _removedCount;
    private int _versionDueCount;
    private int _forgottenCount;

    /// <summary>
    /// Gets the number of entries, forgotten ones included until the next <see cref="Compact"/>: the
    /// bound of every index walk, not the number of tracked entities.
    /// </summary>
    public int Count => _count;

    /// <summary>Gets the number of entities tracked now: the identity map's, forgotten entries excluded.</summary>
    public int TrackedCount => _identityMap.Count;

    /// <summary>Gets the number of entries waiting for an insert (<see cref="EntryState.New"/>).</summary>
    public int NewCount => _newCount;

    /// <summary>Gets the number of entries waiting for a delete (<see cref="EntryState.Removed"/>).</summary>
    public int RemovedCount => _removedCount;

    /// <summary>Gets the number of entries whose owner guard is due or being written (ADR-0024).</summary>
    public int VersionDueCount => _versionDueCount;

    /// <summary>
    /// Gets whether enough slots are forgotten to compact: at least 16, and at least half of the
    /// entries (ADR-0031, Decision 6). One comparison when none is forgotten.
    /// </summary>
    public bool IsSparse =>
        _forgottenCount >= MinimumForgottenToCompact && _forgottenCount * 2 >= _count;

    /// <summary>Finds the entry of an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="index">The entry index, when found.</param>
    /// <returns><see langword="true"/> if the identifier is tracked.</returns>
    public bool TryFindIndex(TId id, out int index) => _identityMap.TryGetValue(id, out index);

    /// <summary>Tracks an entity added to the session; it has no snapshot until it is inserted.</summary>
    /// <param name="id">Its identifier, which must not be tracked yet.</param>
    /// <param name="entity">The entity.</param>
    public void AddNew(TId id, TEntity entity) => Append(id, entity, default, EntryState.New);

    /// <summary>Tracks an entity read from the database.</summary>
    /// <param name="id">Its identifier, which must not be tracked yet.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">Its state as read.</param>
    public void AddLoaded(TId id, TEntity entity, in TSnapshot snapshot) =>
        Append(id, entity, snapshot, EntryState.Loaded);

    /// <summary>Tracks an entity as marked for deletion, so the next flush deletes its row.</summary>
    /// <param name="id">Its identifier, which must not be tracked yet.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">Its state as the session found it.</param>
    /// <returns>The index of the new entry.</returns>
    public int AddRemoved(TId id, TEntity entity, in TSnapshot snapshot) =>
        Append(id, entity, snapshot, EntryState.Removed);

    /// <summary>
    /// Makes room for <paramref name="additional"/> more entries in one step, so a publication of
    /// many entries grows the arrays and the identity map once to the size it needs, not by doubling
    /// through every size on the way. A request that fits changes nothing; one that does not grows to
    /// at least twice the room there is, so many small reservations still grow geometrically. (Twice
    /// a capacity that overflows is negative, and the larger of it and the room needed is the latter.)
    /// </summary>
    /// <param name="additional">The number of entries about to be added.</param>
    public void Reserve(int additional)
    {
        var needed = _count + additional;

        if (needed > _entities.Length)
        {
            Resize(Math.Max(InitialCapacity, Math.Max(needed, _entities.Length * 2)));
        }

        if (_identityMap.Count + additional > _identityMap.Capacity)
        {
            _identityMap.EnsureCapacity(
                Math.Max(_identityMap.Count + additional, _identityMap.Capacity * 2)
            );
        }
    }

    /// <summary>Finds the entry that holds an instance, whatever identifier it now answers to.</summary>
    /// <remarks>
    /// A scan of every entry: it is for the rare miss of an identifier lookup, never for the paths
    /// that add, get or hydrate.
    /// </remarks>
    /// <param name="entity">The instance.</param>
    /// <param name="index">The entry index, when found.</param>
    /// <returns><see langword="true"/> if the instance is tracked.</returns>
    public bool TryFindInstance(TEntity entity, out int index)
    {
        for (index = 0; index < _count; index++)
        {
            if (ReferenceEquals(_entities[index], entity))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Stops tracking an entry: the identifier it was tracked with leaves the identity map, and the
    /// entry keeps its index but holds nothing. Forgetting a forgotten entry does nothing.
    /// </summary>
    /// <param name="index">The entry index.</param>
    public void Forget(int index)
    {
        if (_states[index] == EntryState.Gone)
        {
            return;
        }

        Leave(_states[index]);
        _identityMap.Remove(_ids[index]);
        _entities[index] = null!;
        _snapshots[index] = default;
        _ids[index] = default!;
        _unseen[index] = false;
        ClearVersionDue(index);
        _states[index] = EntryState.Gone;
        _forgottenCount++;
    }

    /// <summary>
    /// Removes the forgotten slots, keeping the order of the live entries, and rewrites the identity
    /// map's indices. Every index held outside the table is invalid afterwards: the caller remaps it
    /// through the returned map.
    /// </summary>
    /// <returns>
    /// For each former index, the entry's new index, or <c>-1</c> for a forgotten slot; its length is
    /// the former <see cref="Count"/>.
    /// </returns>
    public int[] Compact()
    {
        var map = new int[_count];
        var next = 0;

        for (var index = 0; index < _count; index++)
        {
            if (_states[index] == EntryState.Gone)
            {
                map[index] = -1;

                continue;
            }

            if (next != index)
            {
                MoveEntry(index, next);
                CollectionsMarshal.GetValueRefOrNullRef(_identityMap, _ids[next]) = next;
            }

            map[index] = next++;
        }

        ClearSlots(next, _count);
        _count = next;
        _forgottenCount = 0;

        return map;
    }

    /// <summary>
    /// Forgets every entry and keeps the capacity, as <see cref="List{T}.Clear"/> does, so a loop
    /// that clears after each page reuses the arrays and the identity map (ADR-0031, Decision 4).
    /// </summary>
    public void Clear()
    {
        ClearSlots(0, _count);
        _identityMap.Clear();
        _count = 0;
        _newCount = 0;
        _removedCount = 0;
        _versionDueCount = 0;
        _forgottenCount = 0;
    }

    private void MoveEntry(int from, int to)
    {
        _entities[to] = _entities[from];
        _snapshots[to] = _snapshots[from];
        _states[to] = _states[from];
        _ids[to] = _ids[from];
        _unseen[to] = _unseen[from];
        _versionDue[to] = _versionDue[from];
    }

    /// <summary>Empties the slots from <paramref name="start"/> to <paramref name="end"/>, so they hold no reference.</summary>
    private void ClearSlots(int start, int end)
    {
        var length = end - start;

        Array.Clear(_entities, start, length);
        Array.Clear(_snapshots, start, length);
        Array.Clear(_states, start, length);
        Array.Clear(_ids, start, length);
        Array.Clear(_unseen, start, length);
        Array.Clear(_versionDue, start, length);
    }

    /// <summary>
    /// Gets the identifier an entry was tracked with, which the entity may no longer hold.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The identifier.</returns>
    public TId IdAt(int index) => _ids[index];

    /// <summary>
    /// Records that an entry came from a delete of an instance the session never saw. The mark
    /// outlives state changes, so a failed flush keeps it; <see cref="MarkLoaded"/> and
    /// <see cref="Forget"/> clear it.
    /// </summary>
    /// <param name="index">The entry index.</param>
    public void MarkUnseen(int index) => _unseen[index] = true;

    /// <summary>
    /// Tells whether an entry came from a delete of an instance the session never saw and has not
    /// been written since: its row may exist although the session never read it.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns><see langword="true"/> if the session knows the instance only by its delete.</returns>
    public bool IsUnseen(int index) => _unseen[index];

    /// <summary>Gets where the owner guard of an entry stands (ADR-0024).</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The flag.</returns>
    public VersionDue VersionDueAt(int index) => _versionDue[index];

    /// <summary>Sets where the owner guard of an entry stands, keeping the count of entries that have one.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="due">The flag.</param>
    public void SetVersionDue(int index, VersionDue due)
    {
        var before = _versionDue[index];

        _versionDueCount += (due == VersionDue.None ? 0 : 1) - (before == VersionDue.None ? 0 : 1);
        _versionDue[index] = due;
    }

    /// <summary>Forgets the guard of an entry; one count read for the common case where no guard is flagged. <see cref="VersionDue.None"/> is zero, so a new slot needs no write.</summary>
    private void ClearVersionDue(int index)
    {
        if (_versionDueCount != 0)
        {
            SetVersionDue(index, VersionDue.None);
        }
    }

    /// <summary>Gets the entity of an entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The entity.</returns>
    public TEntity EntityAt(int index) => _entities[index];

    /// <summary>Gets the snapshot of an entry, by reference, so it is never copied to compare.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>A read-only reference to the snapshot.</returns>
    public ref readonly TSnapshot SnapshotAt(int index) => ref _snapshots[index];

    /// <summary>Gets the state of an entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The state.</returns>
    public EntryState StateAt(int index) => _states[index];

    /// <summary>Changes the state of an entry.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="state">The new state.</param>
    public void SetState(int index, EntryState state)
    {
        Leave(_states[index]);
        Enter(state);
        _states[index] = state;
    }

    /// <summary>
    /// Replaces the snapshot of an entry with another state of its entity, keeping its state: a
    /// refresh of a loaded entity from a row, which makes the row the state nothing is pending against.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <param name="snapshot">The entity's state as the row gave it.</param>
    public void ReplaceSnapshot(int index, in TSnapshot snapshot) => _snapshots[index] = snapshot;

    /// <summary>
    /// Records that an entry matches the database again, which also makes it seen: the session no
    /// longer knows it by a delete alone.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <param name="snapshot">Its state as written.</param>
    public void MarkLoaded(int index, in TSnapshot snapshot)
    {
        Leave(_states[index]);
        _snapshots[index] = snapshot;
        _states[index] = EntryState.Loaded;
        _unseen[index] = false;
        ClearVersionDue(index);
    }

    private int Append(TId id, TEntity entity, in TSnapshot snapshot, EntryState state)
    {
        if (!_identityMap.TryAdd(id, _count))
        {
            throw new InvalidOperationException(
                $"Identifier '{id}' of '{typeof(TEntity).Name}' is already tracked."
            );
        }

        if (_count == _entities.Length)
        {
            Grow();
        }

        _entities[_count] = entity;
        _snapshots[_count] = snapshot;
        _states[_count] = state;
        _ids[_count] = id;
        _unseen[_count] = false;
        Enter(state);

        return _count++;
    }

    /// <summary>Counts an entry that takes a state; every state change goes through here and <see cref="Leave"/>.</summary>
    private void Enter(EntryState state)
    {
        switch (state)
        {
            case EntryState.New:
                _newCount++;

                break;
            case EntryState.Removed:
                _removedCount++;

                break;
        }
    }

    /// <summary>Stops counting an entry in the state it leaves.</summary>
    private void Leave(EntryState state)
    {
        switch (state)
        {
            case EntryState.New:
                _newCount--;

                break;
            case EntryState.Removed:
                _removedCount--;

                break;
        }
    }

    private void Grow() =>
        Resize(Math.Max(InitialCapacity, Math.Max(_count + 1, _entities.Length * 2)));

    private void Resize(int capacity)
    {
        Array.Resize(ref _entities, capacity);
        Array.Resize(ref _snapshots, capacity);
        Array.Resize(ref _states, capacity);
        Array.Resize(ref _ids, capacity);
        Array.Resize(ref _unseen, capacity);
        Array.Resize(ref _versionDue, capacity);
    }
}
