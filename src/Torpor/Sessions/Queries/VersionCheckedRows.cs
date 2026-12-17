using System;
using System.Data.Common;
using Torpor.Diagnostics;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Shape-ordered rows read with a lock (ADR-0020, Decision 5): a row whose entity the session
/// already tracks gives the tracked instance, never overwritten, and a versioned one must hold the
/// row's version. The first mismatch is recorded while the rows are read and thrown by
/// <see cref="End"/>, once the reader closed, so a locked query never hands back a stale instance
/// and no fetch statement runs after one.
/// </summary>
/// <remarks>
/// A mutable struct held by the entity materializer, like the other row sources, so recording
/// allocates nothing and an unlocked query, which keeps its own row source, pays nothing. It never
/// stages: a lock needs the user's transaction, inside which rows join the identity map as they
/// are read (ADR-0020, Decision 2).
/// </remarks>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal struct VersionCheckedRows<TEntity> : IEntityRows<TEntity>
    where TEntity : class
{
    private readonly EntityTracker<TEntity> _tracker;
    private readonly ReadMode _mode;

    private StaleObjectStateException? _stale;

    /// <summary>Prepares the rows of one locked command.</summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="mode">How the call tracks the entities it reads (ADR-0032, Decision 3).</param>
    public VersionCheckedRows(EntityTracker<TEntity> tracker, ReadMode mode)
    {
        _tracker = tracker;
        _mode = mode;
    }

    public readonly IEntityStaging Staging => _tracker;

    /// <summary>Refuses to stage: locked rows are read inside the user's transaction only.</summary>
    /// <param name="staged">Whether the reading call stages its new entities.</param>
    /// <exception cref="InvalidOperationException"><paramref name="staged"/> is <see langword="true"/>.</exception>
    public readonly void Stage(bool staged)
    {
        if (staged)
        {
            throw new InvalidOperationException(
                "Locked rows are never staged: a lock is read inside the user's transaction."
            );
        }
    }

    /// <summary>Does nothing: the select lists the shape's columns in its own order.</summary>
    public readonly void Begin(DbDataReader reader) { }

    /// <summary>Turns the current row into the tracked or new entity, recording the first stale one.</summary>
    /// <param name="reader">The reader, positioned on a row.</param>
    /// <returns>The entity.</returns>
    public TEntity Read(DbDataReader reader)
    {
        var entity = _tracker.MaterializeLocked(
            reader,
            default(OrderedColumns),
            _mode,
            out var stale
        );

        if (stale is { } entry)
        {
            _stale ??= _tracker.StaleAt(entry);
        }

        return entity;
    }

    public readonly bool IsSameEntity(TEntity first, TEntity candidate) =>
        ReferenceEquals(first, candidate);

    /// <summary>Throws the first mismatch recorded while the rows were read.</summary>
    /// <exception cref="StaleObjectStateException">A returned row's tracked entity has another version.</exception>
    public readonly void End()
    {
        if (_stale is { } stale)
        {
            throw TorporTelemetry.Raised(stale, stale.EntityType);
        }
    }
}
