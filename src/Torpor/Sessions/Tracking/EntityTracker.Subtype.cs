using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Diagnostics;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Implemented by root entity trackers so <see cref="SubtypeTracker{TRoot, TSub, TId}"/> can
/// perform pre-mutation subtype checks without adding virtual dispatch stubs to flat trackers.
/// </summary>
internal interface IRootSubtypeTracker<TRoot, TId>
    where TRoot : class
    where TId : notnull, IEquatable<TId>
{
    bool TryFindAs<TSub>(TId id, ReadMode mode, out TSub? entity)
        where TSub : class, TRoot;

    bool TryFindAs<TSub>(TId id, out TSub? entity)
        where TSub : class, TRoot;

    bool TryFindStagedAs<TSub>(TId id, [MaybeNullWhen(false)] out TSub entity)
        where TSub : class, TRoot;

    TSub? LoadAs<TSub>(DbDataReader reader, TId requestedId, ReadMode mode)
        where TSub : class, TRoot;

    TSub? LoadLockedAs<TSub>(DbDataReader reader, TId requestedId, ReadMode mode)
        where TSub : class, TRoot;

    TSub MaterializeAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
        where TSub : class, TRoot
        where TColumns : struct, IColumnMap;

    TSub MaterializeLockedAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        ReadMode mode,
        out int? stale
    )
        where TSub : class, TRoot
        where TColumns : struct, IColumnMap;

    TSub MaterializeStagedAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
        where TSub : class, TRoot
        where TColumns : struct, IColumnMap;
}

internal sealed partial class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : IRootSubtypeTracker<TEntity, TId>
{
    bool IRootSubtypeTracker<TEntity, TId>.TryFindAs<TSub>(TId id, ReadMode mode, out TSub? entity)
        where TSub : class
    {
        if (!_entries.TryFindIndex(id, out var index))
        {
            entity = null;

            return false;
        }

        entity = TrackedAs<TSub>(index, id, mode);

        return true;
    }

    bool IRootSubtypeTracker<TEntity, TId>.TryFindAs<TSub>(TId id, out TSub? entity)
        where TSub : class
    {
        if (!_entries.TryFindIndex(id, out var index))
        {
            entity = null;

            return false;
        }

        entity = IsRemoved(_entries.StateAt(index))
            ? null
            : RequireSubtype<TSub>(_entries.EntityAt(index), id);

        return true;
    }

    bool IRootSubtypeTracker<TEntity, TId>.TryFindStagedAs<TSub>(
        TId id,
        [MaybeNullWhen(false)] out TSub entity
    )
    {
        if (_staged is { IsOpen: true } open && open.TryFind(id, out var found))
        {
            entity = RequireSubtype<TSub>(found, id);

            return true;
        }

        entity = null;

        return false;
    }

    TSub? IRootSubtypeTracker<TEntity, TId>.LoadAs<TSub>(
        DbDataReader reader,
        TId requestedId,
        ReadMode mode
    )
        where TSub : class
    {
        var columns = default(OrderedColumns);

        return TryFindEntryOfRow(reader, columns, requestedId, out var id, out var index)
            ? TrackedAs<TSub>(index, id, mode)
            : TrackLoadedAs<TSub, OrderedColumns>(reader, columns, id, mode.Tracking);
    }

    TSub? IRootSubtypeTracker<TEntity, TId>.LoadLockedAs<TSub>(
        DbDataReader reader,
        TId requestedId,
        ReadMode mode
    )
        where TSub : class
    {
        var columns = default(OrderedColumns);

        if (!TryFindEntryOfRow(reader, columns, requestedId, out var id, out var index))
        {
            return TrackLoadedAs<TSub, OrderedColumns>(reader, columns, id, mode.Tracking);
        }

        if (IsRemoved(_entries.StateAt(index)))
        {
            return null;
        }

        var typed = RequireSubtype<TSub>(_entries.EntityAt(index), id);

        if (
            TPersistence.Shape.DiscriminatorOrdinal >= 0
            && StandingAt(index) == EntityStanding.Loaded
        )
        {
            VerifyRowTypeTag(index, id, reader, columns);
        }

        // A stale row fails before promoting, keeping the tracked entry untouched.
        if (IsStaleRow(index, reader, columns))
        {
            throw TorporTelemetry.Raised(StaleAt(index), typeof(TEntity));
        }

        if (Promotes(index, mode))
        {
            Promote(index);
        }

        return typed;
    }

    TSub IRootSubtypeTracker<TEntity, TId>.MaterializeAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
    {
        var id = Reader.ReadVerifiedId(reader, columns);

        if (_entries.TryFindIndex(id, out var index))
        {
            var typed = RequireSubtypeRow<TSub, TColumns>(index, id, reader, columns, mode);

            // RequireSubtypeRow left the row to a promotion alone.
            Hit(index, reader, columns, refresh, mode, verifyTypeTag: Promotes(index, mode));
            added = false;

            return typed;
        }

        added = true;

        return TrackLoadedAs<TSub, TColumns>(reader, columns, id, mode.Tracking);
    }

    TSub IRootSubtypeTracker<TEntity, TId>.MaterializeLockedAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        ReadMode mode,
        out int? stale
    )
    {
        var id = Reader.ReadVerifiedId(reader, columns);

        if (!_entries.TryFindIndex(id, out var index))
        {
            stale = null;

            return TrackLoadedAs<TSub, TColumns>(reader, columns, id, mode.Tracking);
        }

        var typed = RequireSubtype<TSub>(_entries.EntityAt(index), id);

        if (
            TPersistence.Shape.DiscriminatorOrdinal >= 0
            && StandingAt(index) == EntityStanding.Loaded
        )
        {
            VerifyRowTypeTag(index, id, reader, columns);
        }

        // A stale row fails the call once its rows are read, so it promotes nothing, as LoadLocked
        // refuses a stale row before it promotes.
        if (IsStaleRow(index, reader, columns))
        {
            stale = index;

            return typed;
        }

        stale = null;
        Hit(index, reader, columns, EntityRefresh.None, mode, verifyTypeTag: false);

        return typed;
    }

    TSub IRootSubtypeTracker<TEntity, TId>.MaterializeStagedAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
    {
        var staged = _staged is { IsOpen: true } open
            ? open
            : throw new InvalidOperationException("No staging set is open for this query.");

        var id = Reader.ReadVerifiedId(reader, columns);

        if (_entries.TryFindIndex(id, out var index))
        {
            var typed = RequireSubtypeRow<TSub, TColumns>(index, id, reader, columns, mode);

            // RequireSubtypeRow left the row to a promotion alone.
            Hit(index, reader, columns, refresh, mode, verifyTypeTag: Promotes(index, mode));
            added = false;

            return typed;
        }

        return StageAs<TSub, TColumns>(staged, reader, columns, id, mode.Tracking, out added);
    }

    /// <summary>
    /// The tracked entity a row of a subtype query hit, after its class and the row's discriminator
    /// were checked, so a row of another class changes nothing (ADR-0034, Section 4.2). An entry
    /// that is not written yet has no row of its own to disagree with, and a hit that promotes
    /// leaves the row to the promotion, which refuses a foreign tenant first.
    /// </summary>
    private TSub RequireSubtypeRow<TSub, TColumns>(
        int index,
        TId id,
        DbDataReader reader,
        TColumns columns,
        ReadMode mode
    )
        where TSub : class, TEntity
        where TColumns : struct, IColumnMap
    {
        var typed = RequireSubtype<TSub>(_entries.EntityAt(index), id);

        if (
            !Promotes(index, mode)
            && _entries.StateAt(index) is EntryState.Loaded or EntryState.Removed
        )
        {
            VerifyRowTypeTag(index, id, reader, columns);
        }

        return typed;
    }

    private TSub? TrackedAs<TSub>(int index, TId id, ReadMode mode)
        where TSub : class, TEntity
    {
        if (IsRemoved(_entries.StateAt(index)))
        {
            return null;
        }

        var typed = RequireSubtype<TSub>(_entries.EntityAt(index), id);

        if (Promotes(index, mode))
        {
            Promote(index);
        }

        return typed;
    }

    private TSub TrackLoadedAs<TSub, TColumns>(
        DbDataReader reader,
        TColumns columns,
        TId id,
        EntityTracking tracking
    )
        where TSub : class, TEntity
        where TColumns : struct, IColumnMap
    {
        var typed = HydrateAs<TSub, TColumns>(reader, columns, id);

        AppendLoaded(id, typed, tracking);

        return typed;
    }

    private TSub StageAs<TSub, TColumns>(
        StagedEntities<TEntity, TId, TSnapshot> staged,
        DbDataReader reader,
        TColumns columns,
        TId id,
        EntityTracking tracking,
        out bool added
    )
        where TSub : class, TEntity
        where TColumns : struct, IColumnMap
    {
        if (staged.TryFind(id, out var duplicate))
        {
            added = false;
            var kept = RequireSubtype<TSub>(duplicate, id);
            VerifyRowClass(duplicate, id, reader, columns);

            return kept;
        }

        var typed = HydrateAs<TSub, TColumns>(reader, columns, id);

        if (_entries.TryFindIndex(id, out _))
        {
            throw AlreadyTracked(id);
        }

        if (AddsReadOnly(tracking))
        {
            staged.AddReadOnly(id, typed);
        }
        else
        {
            staged.Add(id, typed, TPersistence.Capture(typed));
        }

        added = true;

        return typed;
    }

    private TSub HydrateAs<TSub, TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TSub : class, TEntity
        where TColumns : struct, IColumnMap
    {
        var hydrated = TPersistence.Hydrate(reader, columns, id);
        var typed = RequireSubtype<TSub>(hydrated, id);

        TPersistence.AttachLoaders(typed, _loaders, EntityOrigin.Loaded);

        return typed;
    }

    private void VerifyRowTypeTag<TColumns>(
        int index,
        TId id,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        VerifyRowClass(_entries.EntityAt(index), id, reader, columns);

    private static void VerifyRowClass<TColumns>(
        TEntity existing,
        TId id,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        TPersistence.VerifyTypeTag(
            reader,
            columns,
            id,
            TPersistence.TypeTagOf(existing),
            existing.GetType()
        );

    private static TSub RequireSubtype<TSub>(TEntity entity, TId id)
        where TSub : class, TEntity =>
        entity is TSub typed ? typed : throw WrongClass(typeof(TSub), id, entity.GetType());
}
