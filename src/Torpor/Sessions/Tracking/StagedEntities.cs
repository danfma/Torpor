using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The entities one query call hydrated while it reads its rows outside an explicit transaction
/// (ADR-0006, Decision 9, "Entity rows are staged"): kept apart from the identity map, in row
/// order, with the snapshot each was captured with, until the call publishes or drops them.
/// </summary>
/// <remarks>
/// <para>
/// A tracker creates it on its first staged call and reuses it for the session's later calls; it is
/// open only between <see cref="Open"/> and <see cref="Close"/>. Not thread-safe, like the session.
/// </para>
/// <para>
/// The entries live in chunks that are never copied or moved (the first holds 4, each of the next
/// six twice the one before, then 512 each), and the identifier lookup is a table of entry indexes
/// kept apart, so a call that stages thousands of rows allocates what it holds, not the doubling
/// garbage of a growing list and dictionary. A closed set keeps its chunks and table for the next
/// call, so a session's later calls allocate nothing for storage.
/// </para>
/// </remarks>
internal sealed class StagedEntities<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    private const int FirstChunkSize = 4;
    private const int GrowingChunks = 7;
    private const int LargestChunkSize = FirstChunkSize << GrowingChunks;
    private const int SlotsInGrowingChunks = FirstChunkSize * ((1 << GrowingChunks) - 1);
    private const int FirstTableSize = 8;

    private readonly List<Staged[]> _chunks = [];

    // Each slot holds the index of an entry plus one, zero when empty; the length is a power of two.
    private int[] _table = [];
    private int _count;

    /// <summary>Gets a value indicating whether a call has the set open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the number of staged entities.</summary>
    public int Count => _count;

    /// <summary>Opens the set for one call.</summary>
    /// <exception cref="InvalidOperationException">
    /// Another call has it open: a query of this entity type is still reading its rows.
    /// </exception>
    public void Open()
    {
        if (IsOpen)
        {
            throw new InvalidOperationException(
                $"A query of '{typeof(TEntity).FullName}' is already open in this session: it is still reading its rows. "
                    + "Finish it before running another query of the same entity."
            );
        }

        IsOpen = true;
    }

    /// <summary>Tells whether an identifier is staged.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns><see langword="true"/> if a row of this call staged it.</returns>
    public bool Contains(TId id) => IndexOf(id) >= 0;

    /// <summary>Finds the staged entity of an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The staged entity, when found.</param>
    /// <returns><see langword="true"/> if a row of this call staged it.</returns>
    public bool TryFind(TId id, [MaybeNullWhen(false)] out TEntity entity)
    {
        var index = IndexOf(id);

        if (index >= 0)
        {
            entity = At(index).Entity;

            return true;
        }

        entity = null;

        return false;
    }

    /// <summary>Stages an entity a row hydrated.</summary>
    /// <param name="id">Its identifier, which must be neither staged nor tracked.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">Its state as read.</param>
    /// <exception cref="InvalidOperationException">The identifier is staged already.</exception>
    public void Add(TId id, TEntity entity, in TSnapshot snapshot)
    {
        if (IndexOf(id) >= 0)
        {
            throw new InvalidOperationException(
                $"Identifier '{id}' of '{typeof(TEntity).Name}' is staged already."
            );
        }

        if ((_count + 1) * 4 > _table.Length * 3)
        {
            Rehash(Math.Max(FirstTableSize, _table.Length * 2));
        }

        var index = _count;
        var (chunk, offset) = Locate(index);

        if (chunk == _chunks.Count)
        {
            _chunks.Add(new Staged[Math.Min(FirstChunkSize << chunk, LargestChunkSize)]);
        }

        _chunks[chunk][offset] = new Staged(id, entity, snapshot);
        _count++;
        Insert(_table, id, index);
    }

    /// <summary>Gets a staged entity, in row order.</summary>
    /// <param name="index">Its position, below <see cref="Count"/>.</param>
    /// <returns>The identifier, the entity and its snapshot, by reference: nothing is copied.</returns>
    public ref readonly Staged At(int index)
    {
        var (chunk, offset) = Locate(index);

        return ref _chunks[chunk][offset];
    }

    /// <summary>Empties and closes the set, so the next call can open it; its storage is kept.</summary>
    public void Close()
    {
        var remaining = _count;

        for (var chunk = 0; remaining > 0; chunk++)
        {
            var used = Math.Min(remaining, _chunks[chunk].Length);

            Array.Clear(_chunks[chunk], 0, used);
            remaining -= used;
        }

        Array.Clear(_table);
        _count = 0;
        IsOpen = false;
    }

    private int IndexOf(TId id)
    {
        if (_count == 0)
        {
            return -1;
        }

        var mask = _table.Length - 1;
        var slot = Spread(id) & mask;

        while (_table[slot] != 0)
        {
            var index = _table[slot] - 1;

            if (EqualityComparer<TId>.Default.Equals(At(index).Id, id))
            {
                return index;
            }

            slot = (slot + 1) & mask;
        }

        return -1;
    }

    private void Rehash(int size)
    {
        var table = new int[size];

        for (var index = 0; index < _count; index++)
        {
            Insert(table, At(index).Id, index);
        }

        _table = table;
    }

    private static void Insert(int[] table, TId id, int index)
    {
        var mask = table.Length - 1;
        var slot = Spread(id) & mask;

        while (table[slot] != 0)
        {
            slot = (slot + 1) & mask;
        }

        table[slot] = index + 1;
    }

    private static int Spread(TId id) =>
        (int)(((uint)EqualityComparer<TId>.Default.GetHashCode(id) * 2654435769u) >> 7);

    /// <summary>Finds the chunk of an entry and its position in it.</summary>
    private static (int Chunk, int Offset) Locate(int index)
    {
        if (index >= SlotsInGrowingChunks)
        {
            var beyond = index - SlotsInGrowingChunks;

            return (GrowingChunks + (beyond / LargestChunkSize), beyond % LargestChunkSize);
        }

        var chunk = BitOperations.Log2((uint)((index / FirstChunkSize) + 1));

        return (chunk, index - (FirstChunkSize * ((1 << chunk) - 1)));
    }

    /// <summary>One staged entity.</summary>
    public readonly record struct Staged(TId Id, TEntity Entity, TSnapshot Snapshot);
}
