using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The entities of one type tracked by a session: an identity map from identifier to entry index,
/// plus the entities, their snapshots, states and identifiers in parallel contiguous arrays, so a
/// flush walks memory in order. An entry is never removed from the arrays, so an index stays valid
/// for the session; a deleted one is only forgotten (<see cref="Forget"/>).
/// </summary>
/// <remarks>Not thread-safe, like the session that owns it.</remarks>
internal sealed class EntityEntryTable<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    private const int InitialCapacity = 4;

    private readonly Dictionary<TId, int> _identityMap = [];

    private TEntity[] _entities = [];
    private TSnapshot[] _snapshots = [];
    private EntryState[] _states = [];
    private TId[] _ids = [];
    private bool[] _unseen = [];
    private int _count;

    /// <summary>
    /// Gets the number of entries, forgotten ones included: an index is never reused, so this is
    /// the bound of every index walk, not the number of tracked entities.
    /// </summary>
    public int Count => _count;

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

    /// <summary>
    /// Tracks an entity the session never saw as marked for deletion, so the next flush deletes its
    /// row. It stays <see cref="IsUnseen"/> until <see cref="MarkSeen"/>.
    /// </summary>
    /// <param name="id">Its identifier, which must not be tracked yet.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">Its state as the session found it.</param>
    public void AddRemoved(TId id, TEntity entity, in TSnapshot snapshot)
    {
        Append(id, entity, snapshot, EntryState.Removed);
        _unseen[_count - 1] = true;
    }

    /// <summary>
    /// Stops tracking an entry: the identifier it was tracked with leaves the identity map, and the
    /// entry keeps its index but holds nothing.
    /// </summary>
    /// <param name="index">The entry index.</param>
    public void Forget(int index)
    {
        _identityMap.Remove(_ids[index]);
        _entities[index] = null!;
        _snapshots[index] = default;
        _ids[index] = default!;
        _unseen[index] = false;
        _states[index] = EntryState.Gone;
    }

    /// <summary>
    /// Gets the identifier an entry was tracked with, which the entity may no longer hold.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns>The identifier.</returns>
    public TId IdAt(int index) => _ids[index];

    /// <summary>
    /// Tells whether an entry was first tracked by a delete of an instance the session never saw,
    /// and has not been seen since.
    /// </summary>
    /// <param name="index">The entry index.</param>
    /// <returns>
    /// <see langword="true"/> if the session knows nothing of the instance but its delete.
    /// </returns>
    public bool IsUnseen(int index) => _unseen[index];

    /// <summary>Records that the session knows the instance as more than a delete.</summary>
    /// <param name="index">The entry index.</param>
    public void MarkSeen(int index) => _unseen[index] = false;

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
    public void SetState(int index, EntryState state) => _states[index] = state;

    /// <summary>Records that an entry matches the database again.</summary>
    /// <param name="index">The entry index.</param>
    /// <param name="snapshot">Its state as written.</param>
    public void MarkLoaded(int index, in TSnapshot snapshot)
    {
        _snapshots[index] = snapshot;
        _states[index] = EntryState.Loaded;
    }

    private void Append(TId id, TEntity entity, in TSnapshot snapshot, EntryState state)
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
        _count++;
    }

    private void Grow()
    {
        var capacity = Math.Max(InitialCapacity, _entities.Length * 2);

        Array.Resize(ref _entities, capacity);
        Array.Resize(ref _snapshots, capacity);
        Array.Resize(ref _states, capacity);
        Array.Resize(ref _ids, capacity);
        Array.Resize(ref _unseen, capacity);
    }
}
