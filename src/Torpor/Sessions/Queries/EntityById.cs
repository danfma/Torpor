using System;
using System.Data.Common;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of a get by identifier: it hydrates the row through the entity's tracker,
/// which tracks it, and stops, since one identifier matches at most one row.
/// </summary>
internal struct EntityById<TEntity, TId> : IMaterializer<TEntity?>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    private readonly EntityTracker<TEntity, TId> _tracker;
    private readonly TId _id;
    private readonly ReadMode _mode;

    private TEntity? _entity;

    public EntityById(EntityTracker<TEntity, TId> tracker, TId id, ReadMode mode)
    {
        _tracker = tracker;
        _id = id;
        _mode = mode;
    }

    /// <summary>Gets the entity, or <see langword="null"/> when no row matched.</summary>
    public readonly TEntity? Result => _entity;

    /// <summary>
    /// Does nothing: the select lists the shape's columns in its own order, so there is nothing to
    /// resolve or validate.
    /// </summary>
    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _entity = _tracker.Load(reader, _id, _mode);

        return false;
    }
}
