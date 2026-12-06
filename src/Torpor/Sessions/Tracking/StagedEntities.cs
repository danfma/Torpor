using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The entities one query call hydrated while it reads its rows outside an explicit transaction
/// (ADR-0006, Decision 9, "Entity rows are staged"): kept apart from the identity map, in row
/// order, with the snapshot each was captured with, until the call publishes or drops them.
/// </summary>
/// <remarks>
/// A tracker creates it on its first staged call and reuses it for the session's later calls; it is
/// open only between <see cref="Open"/> and <see cref="Close"/>. Not thread-safe, like the session.
/// </remarks>
internal sealed class StagedEntities<TEntity, TId, TSnapshot>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
{
    private readonly Dictionary<TId, int> _indexById = [];
    private readonly List<Staged> _entities = [];

    /// <summary>Gets a value indicating whether a call has the set open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the number of staged entities.</summary>
    public int Count => _entities.Count;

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
    public bool Contains(TId id) => _indexById.ContainsKey(id);

    /// <summary>Finds the staged entity of an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The staged entity, when found.</param>
    /// <returns><see langword="true"/> if a row of this call staged it.</returns>
    public bool TryFind(TId id, [MaybeNullWhen(false)] out TEntity entity)
    {
        if (_indexById.TryGetValue(id, out var index))
        {
            entity = _entities[index].Entity;

            return true;
        }

        entity = null;

        return false;
    }

    /// <summary>Stages an entity a row hydrated.</summary>
    /// <param name="id">Its identifier, which must be neither staged nor tracked.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="snapshot">Its state as read.</param>
    public void Add(TId id, TEntity entity, in TSnapshot snapshot)
    {
        _indexById.Add(id, _entities.Count);
        _entities.Add(new Staged(id, entity, snapshot));
    }

    /// <summary>Gets a staged entity, in row order.</summary>
    /// <param name="index">Its position, below <see cref="Count"/>.</param>
    /// <returns>The identifier, the entity and its snapshot.</returns>
    public Staged At(int index) => _entities[index];

    /// <summary>Empties and closes the set, so the next call can open it.</summary>
    public void Close()
    {
        _indexById.Clear();
        _entities.Clear();
        IsOpen = false;
    }

    /// <summary>One staged entity.</summary>
    public readonly record struct Staged(TId Id, TEntity Entity, TSnapshot Snapshot);
}
