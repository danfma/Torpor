using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The entities one query call hydrated while it reads its rows outside an explicit transaction
/// (ADR-0006, Decision 9, "Entity rows are staged"): kept apart from the identity map, in row
/// order, with the snapshot each was captured with, until the call publishes or drops them. A call
/// reads in one tracking (ADR-0032, Decision 3), so the set holds it once: a read-only call skips
/// <c>Capture</c>, its rows keep the snapshot slot at <c>default</c>, and its entities are
/// published read-only.
/// </summary>
/// <remarks>
/// <para>
/// A tracker creates it on its first staged call and reuses it for the session's later calls; it is
/// open only between <see cref="Open"/> and <see cref="Close"/>. Not thread-safe, like the session.
/// </para>
/// <para>
/// The entries live in chunks that are never copied or moved (the first holds 4, each of the next
/// six twice the one before, then 512 each); the lookup by identifier is a
/// <see cref="StagedIdentifierIndex{TId}"/>. A call that stages thousands of rows therefore
/// allocates what it holds, not the garbage of a list and a dictionary that double while they grow.
/// </para>
/// <para>
/// <b>Retention.</b> <see cref="Close"/> clears the entries (so a closed set holds no entity) but
/// keeps the storage, as the list and dictionary this replaced did with <c>Clear</c>: until the
/// session is disposed, a tracker keeps what its largest call needed, one slot of an entry (its
/// identifier, entity reference and snapshot, 80 B for a three-column entity) plus 4 to 8 B of table
/// for every row of that call. What the later calls of the session gain is not new; the gain is on
/// a session's first call, which no longer pays for growing.
/// </para>
/// </remarks>
internal sealed class StagedEntities<TEntity, TId, TSnapshot> : IStagedIdentifiers<TId>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    private const int FirstChunkSize = 4;
    private const int GrowingChunks = 7;
    private const int LargestChunkSize = FirstChunkSize << GrowingChunks;
    private const int SlotsInGrowingChunks = FirstChunkSize * ((1 << GrowingChunks) - 1);

    private readonly List<Staged[]> _chunks = [];
    private readonly StagedIdentifierIndex<TId> _index;

    private int _count;

    public StagedEntities() => _index = new StagedIdentifierIndex<TId>(this);

    /// <summary>Gets a value indicating whether a call has the set open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the number of staged entities.</summary>
    public int Count => _count;

    /// <summary>Gets how the staged entities are tracked once published; meaningful while <see cref="Count"/> is not 0.</summary>
    public EntityTracking Tracking { get; private set; }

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
    public bool Contains(TId id) => _index.Find(id) >= 0;

    /// <summary>Finds the staged entity of an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The staged entity, when found.</param>
    /// <returns><see langword="true"/> if a row of this call staged it.</returns>
    public bool TryFind(TId id, [MaybeNullWhen(false)] out TEntity entity)
    {
        var index = _index.Find(id);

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
    /// <exception cref="ArgumentException">The identifier is staged already, as a dictionary's <c>Add</c> says.</exception>
    public void Add(TId id, TEntity entity, in TSnapshot snapshot) =>
        Add(id, entity, snapshot, EntityTracking.Writable);

    /// <summary>
    /// Stages an entity a read-only call's row hydrated: <c>Capture</c> is skipped, and its slot keeps
    /// <c>default</c>, which publication never reads (ADR-0032, Decision 3).
    /// </summary>
    /// <param name="id">Its identifier, which must be neither staged nor tracked.</param>
    /// <param name="entity">The entity.</param>
    /// <exception cref="ArgumentException">The identifier is staged already, as a dictionary's <c>Add</c> says.</exception>
    public void AddReadOnly(TId id, TEntity entity) =>
        Add(id, entity, default, EntityTracking.ReadOnly);

    private void Add(TId id, TEntity entity, in TSnapshot snapshot, EntityTracking tracking)
    {
        if (_count == 0)
        {
            Tracking = tracking;
        }
        else if (Tracking != tracking)
        {
            throw new InvalidOperationException(
                $"Invariant: one call staged '{typeof(TEntity).FullName}' rows in two trackings ({Tracking} and {tracking}); a call reads in one."
            );
        }

        _index.Add(id);

        var (chunk, offset) = Locate(_count);

        if (chunk == _chunks.Count)
        {
            _chunks.Add(new Staged[ChunkSize(chunk)]);
        }

        _chunks[chunk][offset] = new Staged(id, entity, snapshot);
        _count++;
    }

    /// <summary>Gets a staged entity, in row order.</summary>
    /// <param name="index">Its position, below <see cref="Count"/>.</param>
    /// <returns>The identifier, the entity and its snapshot, by reference: nothing is copied.</returns>
    public ref readonly Staged At(int index)
    {
        var (chunk, offset) = Locate(index);

        return ref _chunks[chunk][offset];
    }

    TId IStagedIdentifiers<TId>.IdentifierAt(int index) => At(index).Id;

    /// <summary>A staged key is reserved while its query call is open (ADR-0006, Decision 9).</summary>
    /// <exception cref="InvalidOperationException">The open set holds the identifier.</exception>
    public void ThrowIfReserved(TId id, string action)
    {
        if (IsOpen && Contains(id))
        {
            throw new InvalidOperationException(
                $"An instance of '{typeof(TEntity).FullName}' with identifier '{id}' is being read by a query of this session; {action} it after the query returns."
            );
        }
    }

    /// <summary>Checks every staged entity against the session's ownership and the identity map, changing neither.</summary>
    /// <exception cref="InvalidOperationException">A staged key is tracked already.</exception>
    public void ThrowIfUnpublishable<TOwnership>(
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        TOwnership ownership
    )
        where TOwnership : struct, IEntityOwnership<TEntity>
    {
        for (var index = 0; index < _count; index++)
        {
            var id = At(index).Id;

            ownership.Ensure(At(index).Entity, TenantAssignment.Verify, TenantOperations.Publish);

            if (entries.TryFindIndex(id, out _))
            {
                throw TrackingRefusals<TEntity, TId>.AlreadyTracked(id);
            }
        }
    }

    /// <summary>Tracks every staged entity as loaded and closes the set, whatever happens.</summary>
    /// <param name="entries">The identity map that takes them.</param>
    /// <param name="readOnly">Whether they are tracked without a snapshot.</param>
    public void PublishInto(EntityEntryTable<TEntity, TId, TSnapshot> entries, bool readOnly)
    {
        try
        {
            entries.Reserve(_count);

            if (readOnly)
            {
                for (var index = 0; index < _count; index++)
                {
                    var entry = At(index);

                    entries.AddReadOnly(entry.Id, entry.Entity);
                }

                return;
            }

            for (var index = 0; index < _count; index++)
            {
                var entry = At(index);

                entries.AddLoaded(entry.Id, entry.Entity, entry.Snapshot);
            }
        }
        finally
        {
            Close();
        }
    }

    /// <summary>Empties and closes the set, so the next call can open it; its storage is kept.</summary>
    public void Close()
    {
        // The index reads the identifiers back, so it forgets them before the entries are cleared.
        _index.Clear();

        var remaining = _count;

        for (var chunk = 0; remaining > 0; chunk++)
        {
            var used = Math.Min(remaining, _chunks[chunk].Length);

            Array.Clear(_chunks[chunk], 0, used);
            remaining -= used;
        }

        _count = 0;
        IsOpen = false;
    }

    /// <summary>Gets the number of slots of a chunk: doubling while the chunks grow, then the largest.</summary>
    private static int ChunkSize(int chunk) =>
        chunk < GrowingChunks ? FirstChunkSize << chunk : LargestChunkSize;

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

    /// <summary>One staged entity; the snapshot of a read-only call's entity is <c>default</c>.</summary>
    public readonly record struct Staged(TId Id, TEntity Entity, TSnapshot Snapshot);
}
