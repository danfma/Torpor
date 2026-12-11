using System;
using System.Data.Common;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The materializer of a locked get by identifier (ADR-0020, Decision 3): the row was read with its
/// lock, so the entity's tracker tracks it, or, when the row's own identifier is tracked already,
/// verifies the tracked entity's version against it; then it stops, since one identifier matches at
/// most one row.
/// </summary>
internal struct LockedEntityById<TEntity, TId> : IMaterializer<TEntity?>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    private readonly EntityTracker<TEntity, TId> _tracker;
    private readonly TId _id;
    private readonly ReadMode _mode;

    private TEntity? _entity;

    public LockedEntityById(EntityTracker<TEntity, TId> tracker, TId id, ReadMode mode)
    {
        _tracker = tracker;
        _id = id;
        _mode = mode;
    }

    /// <summary>Gets the entity, or <see langword="null"/> when no row matched.</summary>
    public readonly TEntity? Result => _entity;

    /// <summary>Does nothing: the select lists the shape's columns in its own order.</summary>
    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _entity = _tracker.LoadLocked(reader, _id, _mode);

        return false;
    }
}
