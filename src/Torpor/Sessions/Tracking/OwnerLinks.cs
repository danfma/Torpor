using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The owner each entry of a key-owning collection's child type belongs to (ADR-0019, Decision 3),
/// indexed in parallel with the tracker's entry table. Other types hold none and pay nothing: the array
/// is allocated by the first link.
/// </summary>
/// <remarks>A mutable struct held in a field of its tracker; <c>default</c> is empty.</remarks>
internal struct OwnerLinks
{
    private const int InitialCapacity = 4;
    private const int GrowthFactor = 2;

    private object?[]? _owners;

    // One key serves every entry: a child type has one key-owning collection, hence one owner type
    // (VerifyKeyOwningChildren in CollectionEdges, TORP0063), and every owner type has one key binder.
    private ICollectionOwnerKey? _key;

    /// <summary>Gets the number of entries the links can hold before the array grows.</summary>
    public readonly int Capacity => _owners?.Length ?? 0;

    /// <summary>Gets the owner an entry is linked to.</summary>
    /// <param name="index">The entry's index.</param>
    /// <returns>The owner, or <see langword="null"/>.</returns>
    public readonly object? OwnerOf(int index) =>
        _owners is { } owners && index < owners.Length ? owners[index] : null;

    /// <summary>Links an entry to an owner unless it belongs to another one.</summary>
    /// <param name="index">The entry's index.</param>
    /// <param name="owner">The owner.</param>
    /// <param name="key">Binds the owner's key.</param>
    /// <param name="linked">The other owner the entry belongs to, when it does.</param>
    /// <returns><see langword="false"/> when the entry belongs to another owner; nothing changed.</returns>
    public bool TryLink(int index, object owner, ICollectionOwnerKey key, out object? linked)
    {
        linked = OwnerOf(index);

        if (CollectionMembership.IsAnotherOwner(linked, owner))
        {
            return false;
        }

        linked = null;
        EnsureCapacity(index);
        _owners![index] = owner;
        _key = key;

        return true;
    }

    /// <summary>Forgets the owner of an entry, so a forgotten entry does not keep its owner's graph alive.</summary>
    /// <param name="index">The entry's index.</param>
    public readonly void Clear(int index)
    {
        if (_owners is { } owners && index < owners.Length)
        {
            owners[index] = null;
        }
    }

    /// <summary>
    /// Forgets the owner of every new entry, so the next cascade pass links again the children that
    /// are still in a collection.
    /// </summary>
    public readonly void ClearNew<TEntity, TId, TSnapshot>(
        EntityEntryTable<TEntity, TId, TSnapshot> entries
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        for (var index = 0; index < entries.Count; index++)
        {
            if (entries.StateAt(index) is EntryState.New)
            {
                Clear(index);
            }
        }
    }

    /// <summary>Finds the first new entry that no owner's collection holds, though the edge says one must.</summary>
    /// <returns>The entry, or -1 when every such child has its owner.</returns>
    public readonly int FindUnownedNew<TEntity, TId, TSnapshot>(
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        OwnerKeyEdge edge
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        for (var index = 0; index < entries.Count; index++)
        {
            if (
                entries.StateAt(index) is EntryState.New
                && OwnerOf(index) is null
                && edge.Owns(entries.EntityAt(index))
            )
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Moves every link to the index its entry took in a compaction of the entry table, dropping the
    /// links of forgotten entries (ADR-0031, Decision 6).
    /// </summary>
    /// <param name="map">For each former index, the new one, or <c>-1</c> for a forgotten entry.</param>
    public readonly void Remap(int[] map)
    {
        if (_owners is not { } owners)
        {
            return;
        }

        var bound = Math.Min(map.Length, owners.Length);

        // The new index of an entry is never above its former one, so moving down in order never
        // overwrites a link not moved yet.
        for (var index = 0; index < bound; index++)
        {
            var owner = owners[index];

            owners[index] = null;

            if (map[index] is var moved and >= 0)
            {
                owners[moved] = owner;
            }
        }
    }

    /// <summary>Forgets every link and keeps the array, for a session that clears (ADR-0031, Decision 4).</summary>
    public readonly void ClearAll()
    {
        if (_owners is { } owners)
        {
            Array.Clear(owners);
        }
    }

    /// <summary>Binds the key of an entry's owner as the next parameter of its <c>INSERT</c>.</summary>
    /// <param name="index">The entry's index.</param>
    /// <param name="sink">Where to add the parameter.</param>
    /// <returns><see langword="false"/> when the entry has no owner, and nothing was bound.</returns>
    public readonly bool TryBind(int index, ParameterSink sink)
    {
        if (OwnerOf(index) is not { } owner || _key is not { } key)
        {
            return false;
        }

        key.BindForInsert(owner, sink);

        return true;
    }

    private void EnsureCapacity(int index)
    {
        if (_owners is { } owners && index < owners.Length)
        {
            return;
        }

        // Doubling, in a long so a large table cannot overflow, as the entry table grows.
        var doubled = Math.Min((long)Capacity * GrowthFactor, Array.MaxLength);

        Array.Resize(ref _owners, (int)Math.Max(Math.Max(InitialCapacity, doubled), index + 1L));
    }
}
