using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Torpor.Diagnostics;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The tracker closed over the generated persistence: every call through
/// <typeparamref name="TPersistence"/> is static, so its loops are monomorphic.
/// </summary>
internal sealed partial class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : EntityTracker<TEntity, TId>,
        ICollectionOwners,
        ICollectionWriteHost
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    private readonly TOwnership _ownership;
    private readonly EntityStatements _statements;
    private readonly AssociationLoaders _loaders;
    private readonly EntityEntryTable<TEntity, TId, TSnapshot> _entries = new();
    private readonly OwnerGuards<TEntity, TId, TSnapshot> _guards;
    private readonly bool _hasCollections = TPersistence.Associations.HasCollections;
    private readonly bool _isVersionGenerated = TPersistence.Shape.IsVersionGenerated;
    private readonly bool _isVersioned = TPersistence.Shape.IsVersioned;

    private OwnerLinks _links;
    private int _ownerLinkWalks;
    private StagedEntities<TEntity, TId, TSnapshot>? _staged;
    private int _pendingWrites;
    private int _verifiedEntries;
    private uint?[]? _returnedVersions;

    /// <summary>
    /// Whether the type is mutable; <see langword="false"/> for a type mapped
    /// <c>Mutable(false)</c>, whose every instance is read-only (ADR-0032, Decision 7). Read from the
    /// shape instead of a field, so the tracker keeps its pinned size.
    /// </summary>
    private static bool IsMutable => TPersistence.Shape.IsMutable;

    public EntityTracker(
        EntityStatements statements,
        int flushRank,
        AssociationLoaders loaders,
        TOwnership ownership
    )
        : base(flushRank)
    {
        _statements = statements;
        _loaders = loaders;
        _ownership = ownership;
        _guards = new OwnerGuards<TEntity, TId, TSnapshot>(_entries);

        if (loaders.HasCollections)
        {
            loaders.BindOwners(this);
        }

        if (TPersistence.Associations.HasElementCollections)
        {
            loaders.AttachElementWrites(new ElementCollectionWriteSource(this));
        }

        if (TPersistence.Shape.IsTenantScoped != ownership.HasTenantPredicate)
        {
            throw new InvalidOperationException(
                "A tenant-scoped shape requires an ownership tracker."
            );
        }
    }

    public override bool HasCollections => _hasCollections;

    public override bool IsOwnedChild => _statements.OwnerKey is not null;

    public override WriteKindSet PossibleWrites
    {
        get
        {
            var elements = _loaders.ElementWrites is null
                ? WriteKindSet.None
                : WriteKindSet.ElementRows;

            var links = TPersistence.Associations.OwnsJoinTables
                ? WriteKindSet.JoinRows
                : WriteKindSet.None;

            return WriteKindSet.EntityRows | elements | links;
        }
    }

    /// <summary>Gets how many times a pass walked the entries to reset or verify owner links.</summary>
    internal int OwnerLinkWalks => _ownerLinkWalks;

    public override bool RequiresMembershipVerification => _ownership.HasTenantPredicate;

    public override AssociationLoaders Loaders => _loaders;

    public override void BindTenant(ParameterSink sink) => Reader.BindTenant(sink);

    /// <summary>
    /// Gets the binding and tenant verification of this type's selects, composed from what the
    /// tracker holds. Built where it is used, not kept in a field, for the same reason as
    /// <see cref="Writer"/>.
    /// </summary>
    private EntityReader<TEntity, TId, TSnapshot, TPersistence, TOwnership> Reader =>
        new(_statements, _ownership);

    /// <summary>
    /// Gets the binding and statements of this type's writes, composed from what the tracker holds.
    /// Built where it is used, not kept in a field: the tracker's size is pinned by the allocation
    /// tests, and a struct field would add padding.
    /// </summary>
    private EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> Writer =>
        new(_statements, _ownership);

    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        // The identifier is read only for the write that found no row: a checked write that
        // succeeded pays for no lookup.
        if (Writer.FoundNoRow(write.Kind, affected))
        {
            throw TorporTelemetry.Raised(StaleAt(write.Index), typeof(TEntity));
        }
    }

    public override int TrackedCount => _entries.TrackedCount;

    public override TrackerFootprint Footprint => new(_entries.Count, _entries.SnapshotCapacity);

    public override bool HasGeneratedVersion => _isVersionGenerated;

    public override bool IsVersioned => _isVersioned;

    public override bool ReturnsVersion(WriteKind kind) => Writer.ReturnsVersion(kind);

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    )
    {
        if (!returned)
        {
            throw Writer.NoReturnedVersion(affected);
        }

        TPersistence.VerifyGeneratedVersion(version);

        var versions = _returnedVersions;

        if (versions is null || write.Index >= versions.Length)
        {
            Array.Resize(ref versions, Math.Max(write.Index + 1, _entries.Count));
            _returnedVersions = versions;
        }

        versions[write.Index] = version;
    }

    public override bool TryFind(TId id, ReadMode mode, out TEntity? entity)
    {
        if (!_entries.TryFindIndex(id, out var index))
        {
            entity = null;

            return false;
        }

        entity = Tracked(index, mode);

        return true;
    }

    public override bool TryFind(TId id, out TEntity? entity)
    {
        if (!_entries.TryFindIndex(id, out var index))
        {
            entity = null;

            return false;
        }

        entity = IsRemoved(_entries.StateAt(index)) ? null : _entries.EntityAt(index);

        return true;
    }

    public override void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder) =>
        Reader.PrepareById(id, rowLock: null, command, binder);

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    ) => Reader.PrepareByKeys(keys, command, binder);

    public override void PrepareSelectByIdLocked(
        TId id,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => Reader.PrepareById(id, rowLock, command, binder);

    public override TEntity? Load(DbDataReader reader, TId requestedId, ReadMode mode)
    {
        var columns = default(OrderedColumns);

        return TryFindEntryOfRow(reader, columns, requestedId, out var id, out var index)
            ? Tracked(index, mode)
            : TrackLoaded(reader, columns, id, mode.Tracking);
    }

    public override TEntity? LoadLocked(DbDataReader reader, TId requestedId, ReadMode mode)
    {
        var columns = default(OrderedColumns);

        if (!TryFindEntryOfRow(reader, columns, requestedId, out var id, out var index))
        {
            return TrackLoaded(reader, columns, id, mode.Tracking);
        }

        if (
            TPersistence.Shape.DiscriminatorOrdinal >= 0
            && StandingAt(index) == EntityStanding.Loaded
        )
        {
            VerifyRowTypeTag(index, id, reader, columns);
        }

        return IsStaleRow(index, reader, columns)
            ? throw TorporTelemetry.Raised(StaleAt(index), typeof(TEntity))
            : Tracked(index, mode);
    }

    public override EntityStanding EntryOf(TEntity entity, out int index) =>
        TryFindTracked(entity, out index) || _entries.TryFindInstance(entity, out index)
            ? StandingAt(index)
            : EntityStanding.Untracked;

    public override void PrepareLock(
        int index,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    )
    {
        command.CommandText = _statements.VerifyLockedRow(rowLock);
        var sink = new ParameterSink(command.Parameters, binder);

        // The tracked id, as a delete binds it: the entity's own may have been altered in memory.
        TPersistence.BindId(_entries.IdAt(index), sink);
        TPersistence.BindVersion(_entries.EntityAt(index), sink);
        _ownership.Bind(sink);
    }

    public override StaleObjectStateException StaleAt(int index) =>
        Writer.Stale(_entries.IdAt(index));

    public override object IdentifierAt(int index) => _entries.IdAt(index);

    public override void PrepareIncrement(int index, DbCommand command, IParameterBinder binder) =>
        command.CommandText = PrepareWrite(
            new PendingWrite(this, index, WriteKind.VersionOnly, default),
            command.Parameters,
            binder
        );

    public override void EnsureIdentifierUnaltered(int index) => ThrowIfIdentifierAltered(index);

    public override void AcceptIncrement(int index, IncrementOutcome outcome)
    {
        var entity = _entries.EntityAt(index);

        if (!_isVersionGenerated)
        {
            VerifyAffected(
                new PendingWrite(this, index, WriteKind.VersionOnly, default),
                outcome.Affected
            );

            TPersistence.AdvanceVersion(entity);

            return;
        }

        if (outcome.Kind == IncrementOutcomeKind.UnreadableVersion)
        {
            throw new InvalidOperationException(
                $"LockMode.Force returned no readable generated version for {typeof(TEntity)} (one uint column, as the dialect must render it), so its entity cannot learn the new one (ADR-0016)."
            );
        }

        if (outcome.Returned is not { } version)
        {
            throw TorporTelemetry.Raised(StaleAt(index), typeof(TEntity));
        }

        TPersistence.AcceptGeneratedVersion(entity, version);
    }

    public override TEntity Materialize<TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
    {
        var id = ReadRowId(reader, columns);

        if (_entries.TryFindIndex(id, out var index))
        {
            Hit(index, reader, columns, refresh, mode);
            added = false;

            return _entries.EntityAt(index);
        }

        added = true;

        return TrackLoaded(reader, columns, id, mode.Tracking);
    }

    public override TEntity MaterializeLocked<TColumns>(
        DbDataReader reader,
        TColumns columns,
        ReadMode mode,
        out int? stale
    )
    {
        var id = ReadRowId(reader, columns);

        if (!_entries.TryFindIndex(id, out var index))
        {
            stale = null;

            return TrackLoaded(reader, columns, id, mode.Tracking);
        }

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

            return _entries.EntityAt(index);
        }

        stale = null;
        Hit(index, reader, columns, EntityRefresh.None, mode, verifyTypeTag: false);

        return _entries.EntityAt(index);
    }

    public override TEntity MaterializeStaged<TColumns>(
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

        var id = ReadRowId(reader, columns);

        if (_entries.TryFindIndex(id, out var index))
        {
            Hit(index, reader, columns, refresh, mode);
            added = false;

            return _entries.EntityAt(index);
        }

        return Stage(staged, reader, columns, id, mode.Tracking, out added);
    }

    public override void OpenStaging() => (_staged ??= new()).Open();

    public override void DropStaged() => _staged?.Close();

    public override void PublishStaged()
    {
        try
        {
            ThrowIfUnpublishable();
        }
        catch
        {
            DropStaged();

            throw;
        }

        PublishValidated();
    }

    public override void ThrowIfUnpublishable()
    {
        var staged = OpenSet();

        for (var index = 0; index < staged.Count; index++)
        {
            var id = staged.At(index).Id;

            _ownership.Ensure(
                staged.At(index).Entity,
                TenantAssignment.Verify,
                TenantOperations.Publish
            );

            if (_entries.TryFindIndex(id, out _))
            {
                throw AlreadyTracked(id);
            }
        }
    }

    public override void PublishValidated()
    {
        var staged = OpenSet();

        try
        {
            _entries.Reserve(staged.Count);

            if (AddsReadOnly(staged.Tracking))
            {
                for (var index = 0; index < staged.Count; index++)
                {
                    var entry = staged.At(index);

                    _entries.AddReadOnly(entry.Id, entry.Entity);
                }

                return;
            }

            for (var index = 0; index < staged.Count; index++)
            {
                var entry = staged.At(index);

                _entries.AddLoaded(entry.Id, entry.Entity, entry.Snapshot);
            }
        }
        finally
        {
            staged.Close();
        }
    }

    public override void Add(TEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (TPersistence.Shape.DiscriminatorOrdinal >= 0)
        {
            _ = TPersistence.TypeTagOf(entity);
        }

        var id = TPersistence.IdOf(entity);

        if (!_entries.TryFindIndex(id, out var index))
        {
            ThrowIfStaged(id, "add");

            // The targets it holds may be new entities that wait for their own Add (ADR-0013,
            // Decision 6); the flush ownership scan verifies them.
            Admit(
                entity,
                EntityOrigin.Added,
                TenantAssignment.AcceptUnset | TenantAssignment.AcceptPendingTargets,
                TenantOperations.Add
            );

            if (IsMutable)
            {
                _entries.AddNew(id, entity);
            }
            else
            {
                _entries.AddNewReadOnly(id, entity);
            }

            return;
        }

        // The identity conflict first: another instance is not the tracked entity, so its
        // ownership, set or not, is not what is wrong with this call.
        if (!ReferenceEquals(_entries.EntityAt(index), entity))
        {
            throw IsRemoved(_entries.StateAt(index)) ? MarkedForDeletion(id) : AlreadyTracked(id);
        }

        // The tracked instance was admitted before, so nothing is filled again and a tenant that
        // was cleared since is refused. The targets it holds may still wait for their own Add.
        _ownership.Ensure(entity, TenantAssignment.AcceptPendingTargets, TenantOperations.Add);

        switch (_entries.StateAt(index))
        {
            case EntryState.Removed:
                CancelDelete(index);

                break;
            case EntryState.Deleting:
                throw BeingWritten(id, "add");
        }
    }

    public override bool Delete(TEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        if (TPersistence.Shape.DiscriminatorOrdinal >= 0)
        {
            _ = TPersistence.TypeTagOf(entity);
        }

        var id = TPersistence.IdOf(entity);

        if (!_entries.TryFindIndex(id, out var index))
        {
            ThrowIfStaged(id, "delete");
            ThrowIfAlteredInstance(entity, id);
            TrackUnseenRemoved(id, entity);

            return false;
        }

        if (!ReferenceEquals(_entries.EntityAt(index), entity))
        {
            throw AlreadyTracked(id);
        }

        // A Delete that only takes back a pending Add writes nothing, so a target that still waits
        // for its own Add does not matter (ADR-0013, Decision 6). One that returns to a DELETE of an
        // unseen row, or deletes a loaded one, is verified in full.
        _ownership.Ensure(
            entity,
            TakesBackPendingAdd(index)
                ? TenantAssignment.AcceptPendingTargets
                : TenantAssignment.Verify,
            TenantOperations.Delete
        );

        switch (_entries.StateAt(index))
        {
            case EntryState.New:
                return ForgetOrReturnToUnseenDelete(index);
            case EntryState.Loaded:
                _entries.SetState(index, EntryState.Removed);

                return false;
            case EntryState.Removed:
                return false;
            default:
                throw BeingWritten(id, "delete");
        }
    }

    public override void BindKey(TId id, ParameterSink sink) => TPersistence.BindId(id, sink);

    public override void CascadeForgotten(TEntity entity, CollectionCascadePass pass)
    {
        if (_hasCollections)
        {
            TPersistence.CascadeCollections(
                entity,
                pass.Enter(entity, CascadeMode.Forgotten, _loaders)
            );
        }
    }

    public override bool Contains(TEntity entity) =>
        (TryFindTracked(entity, out var index) || _entries.TryFindInstance(entity, out index))
        && StandingAt(index) != EntityStanding.Removed;

    public override void Evict(TEntity entity, EntityEviction eviction)
    {
        if (!TryFindTracked(entity, out var index) && !_entries.TryFindInstance(entity, out index))
        {
            return;
        }

        // Forgotten before its collections are visited, so a cycle back to it finds nothing to evict.
        _entries.Forget(index);
        _links.Clear(index);
        ForgetReturnedVersion(index);

        if (_hasCollections)
        {
            eviction.DetachOwnedQueues(entity);
        }

        // Cannot merge with the collection visits above/below: owned queues must detach before
        // child eviction walks them, while the evicted entity itself must still be removed from
        // every other owner's unloaded queue.
        eviction.RemoveFromUnloadedQueues(entity);

        if (_hasCollections)
        {
            TPersistence.CascadeCollections(entity, eviction.Enter(entity, _loaders));
        }
    }

    public override bool IsWriting => _pendingWrites > 0;

    public override void Clear(EntityEviction eviction)
    {
        if (_hasCollections)
        {
            for (var index = 0; index < _entries.Count; index++)
            {
                if (_entries.StateAt(index) != EntryState.Gone)
                {
                    var entity = _entries.EntityAt(index);

                    TPersistence.CascadeCollections(entity, eviction.Enter(entity, _loaders));
                }
            }
        }

        _entries.Clear();
        _links.ClearAll();
        ClearReturnedVersions();
        _loaders.ResetMarks();
        _loaders.SessionCleared();
        _verifiedEntries = 0;
    }

    public override void CompactIfSparse()
    {
        if (!_entries.IsSparse)
        {
            return;
        }

        var map = _entries.Compact();

        _links.Remap(map);
        RemapReturnedVersions(map);
        _loaders.RemapMarks(map, _entries.Count);
        _verifiedEntries = 0;
    }

    private void ClearReturnedVersions()
    {
        if (_returnedVersions is { } versions)
        {
            Array.Clear(versions);
        }
    }

    /// <summary>Moves each returned version with its entry; outside a flush every slot is empty, so this only keeps the arrays parallel.</summary>
    private void RemapReturnedVersions(int[] map)
    {
        if (_returnedVersions is not { } versions)
        {
            return;
        }

        var bound = Math.Min(map.Length, versions.Length);

        for (var index = 0; index < bound; index++)
        {
            var version = versions[index];

            versions[index] = null;

            if (map[index] is var moved and >= 0)
            {
                versions[moved] = version;
            }
        }
    }

    public override EntityStanding StandingOf(TEntity entity)
    {
        var id = TPersistence.IdOf(entity);

        if (
            !_entries.TryFindIndex(id, out var index)
            || !ReferenceEquals(_entries.EntityAt(index), entity)
        )
        {
            return EntityStanding.Untracked;
        }

        return StandingAt(index);
    }

    /// <inheritdoc />
    public override bool HasValidMembership(TEntity entity) => _ownership.IsOwned(entity);

    public override void EnsureMembership(TEntity entity, string operation)
    {
        if (CollectionMembership.RefusesTenant(entity, this))
        {
            _ownership.Ensure(entity, TenantAssignment.Verify, operation);
        }
    }

    public override object? OwnerOf(TEntity entity) =>
        TryFindTracked(entity, out var index) ? _links.OwnerOf(index) : null;

    public override object IdentifierOf(TEntity entity) => TPersistence.IdOf(entity);

    public override TId IdOf(TEntity entity) => TPersistence.IdOf(entity);

    public override bool TryFindStaged(TId id, [MaybeNullWhen(false)] out TEntity entity)
    {
        if (_staged is { IsOpen: true } open)
        {
            return open.TryFind(id, out entity);
        }

        entity = null;

        return false;
    }

    public override bool WasDeletedUnseen(TEntity entity) =>
        TryFindTracked(entity, out var index) && _entries.IsUnseen(index);

    public override bool TryLinkOwner(
        TEntity entity,
        object owner,
        ICollectionOwnerKey key,
        out object? linked
    )
    {
        linked = null;

        if (TryFindTracked(entity, out var index))
        {
            return _links.TryLink(index, owner, key, out linked);
        }

        // Tracked under the identifier it had: refuse rather than leave it without an owner.
        ThrowIfAlteredInstance(entity, TPersistence.IdOf(entity));

        return true;
    }

    public override void ResetNewOwnerLinks()
    {
        if (_statements.OwnerKey is null || _entries.NewCount == 0)
        {
            return;
        }

        _ownerLinkWalks++;

        for (var index = 0; index < _entries.Count; index++)
        {
            if (_entries.StateAt(index) is EntryState.New)
            {
                _links.Clear(index);
            }
        }
    }

    public override void VerifyOwnerLinks()
    {
        if (_statements.OwnerKey is not { } edge || _entries.NewCount == 0)
        {
            return;
        }

        _ownerLinkWalks++;

        for (var index = 0; index < _entries.Count; index++)
        {
            if (
                _entries.StateAt(index) is EntryState.New
                && _links.OwnerOf(index) is null
                && edge.Owns(_entries.EntityAt(index))
            )
            {
                throw UnownedChild(index, edge);
            }
        }
    }

    private InvalidOperationException UnownedChild(int index, OwnerKeyEdge edge) =>
        new(
            $"'{_entries.EntityAt(index).GetType().Name}' with identifier '{_entries.IdAt(index)}' is a child of the collection {edge.Owner}.{edge.Collection}, which owns its key {edge.Columns}, but it is in no {edge.Owner}'s collection: add it to its owner's collection."
        );

    private bool TryFindTracked(TEntity entity, out int index) =>
        _entries.TryFindIndex(TPersistence.IdOf(entity), out index)
        && ReferenceEquals(_entries.EntityAt(index), entity);

    private EntityStanding StandingAt(int index) =>
        _entries.StateAt(index) switch
        {
            EntryState.New => EntityStanding.New,
            var state when IsRemoved(state) => EntityStanding.Removed,
            _ => EntityStanding.Loaded,
        };

    /// <summary>
    /// Reads the key of a row selected by <paramref name="requestedId"/>, once, and finds the entry
    /// that already tracks the row. <c>Get</c> probed <paramref name="requestedId"/> and missed it,
    /// so only a different key needs a second probe.
    /// </summary>
    /// <returns><see langword="true"/> if the row's own identifier is tracked.</returns>
    private bool TryFindEntryOfRow(
        DbDataReader reader,
        OrderedColumns columns,
        TId requestedId,
        out TId id,
        out int index
    )
    {
        id = ReadRowId(reader, columns);
        index = default;

        return !EqualityComparer<TId>.Default.Equals(id, requestedId)
            && _entries.TryFindIndex(id, out index);
    }

    /// <summary>
    /// Overwrites the entity of an entry with the current row (ADR-0023, Amendment 2). Only an entry
    /// that is loaded or marked for deletion takes it: the others are not the state their row holds.
    /// A full refresh captures the snapshot again, so nothing is pending afterwards; a version
    /// refresh leaves the snapshot, whose own copy of the version dirty checking never compares.
    /// </summary>
    private void RefreshTracked<TColumns>(
        int index,
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh
    )
        where TColumns : struct, IColumnMap
    {
        if (
            refresh == EntityRefresh.None
            || _entries.StateAt(index) is not (EntryState.Loaded or EntryState.Removed)
        )
        {
            return;
        }

        var entity = _entries.EntityAt(index);

        if (refresh == EntityRefresh.Version)
        {
            RefreshRowVersion(entity, reader, columns);

            return;
        }

        RefreshRow(entity, reader, columns);

        // A read-only entry takes the members and keeps no snapshot (ADR-0032, Decision 5).
        if (!ReadOnlyAt(index))
        {
            _entries.ReplaceSnapshot(index, TPersistence.Capture(entity));
        }
    }

    /// <summary>
    /// Hydrates a row no entry tracks and tracks it as loaded, in the call's tracking; an immutable
    /// type's row is read-only whatever the call asked (ADR-0032, Decision 7).
    /// </summary>
    private TEntity TrackLoaded<TColumns>(
        DbDataReader reader,
        TColumns columns,
        TId id,
        EntityTracking tracking
    )
        where TColumns : struct, IColumnMap
    {
        var entity = Hydrated(reader, columns, id);

        AppendLoaded(id, entity, tracking);

        return entity;
    }

    /// <summary>
    /// The entity of an entry as <c>Get</c> answers it: null when it is marked for deletion,
    /// otherwise promoted first when the call's mode promotes it.
    /// </summary>
    private TEntity? Tracked(int index, ReadMode mode)
    {
        if (IsRemoved(_entries.StateAt(index)))
        {
            return null;
        }

        if (Promotes(index, mode))
        {
            Promote(index);
        }

        return _entries.EntityAt(index);
    }

    /// <summary>
    /// Tells whether the row of an entry holds another version than its loaded entity (ADR-0020,
    /// Decisions 3 and 5). An entry that is new has no row of its own to compare, and one marked for
    /// deletion is answered as an unlocked read answers it.
    /// </summary>
    private bool IsStaleRow<TColumns>(int index, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        StandingAt(index) == EntityStanding.Loaded
        && !MatchesRowVersion(_entries.EntityAt(index), reader, columns);

    public override void BeginFlush() => _verifiedEntries = 0;

    public override void VerifyOwnership() => VerifyOwnershipThrough(_entries.Count);

    public override bool RefusesOwnership()
    {
        if (!_ownership.HasTenantPredicate)
        {
            return false;
        }

        for (var index = 0; index < _entries.Count; index++)
        {
            if (RefusesOwnershipAt(index))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override void VerifyOwnershipThrough(int count)
    {
        if (!_ownership.HasTenantPredicate)
        {
            return;
        }

        for (; _verifiedEntries < count; _verifiedEntries++)
        {
            if (RefusesOwnershipAt(_verifiedEntries))
            {
                _ownership.Ensure(
                    _entries.EntityAt(_verifiedEntries),
                    TenantAssignment.Verify,
                    TenantOperations.Flush
                );
            }
        }
    }

    /// <summary>
    /// Tells whether the scan refuses an entry: one that will be written and whose tenant is not the
    /// session's. A read-only loaded entry writes nothing, so it is skipped (ADR-0032, Decision 2).
    /// </summary>
    private bool RefusesOwnershipAt(int index) =>
        _entries.StateAt(index) switch
        {
            EntryState.New or EntryState.Removed => true,
            EntryState.Loaded => !ReadOnlyAt(index),
            _ => false,
        } && !HasValidMembership(_entries.EntityAt(index));

    public override void CascadeCollections(ICollectionVisitor visitor)
    {
        for (var index = 0; index < _entries.Count && !visitor.IsComplete; index++)
        {
            var state = _entries.StateAt(index);

            if (state != EntryState.Loaded)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            TPersistence.CascadeCollections(
                entity,
                visitor.Enter(entity, CascadeMode.Loaded, _loaders)
            );
        }
    }

    public override void CascadeCollections(ICollectionInspection inspection)
    {
        for (var index = 0; index < _entries.Count && !inspection.IsComplete; index++)
        {
            if (_entries.StateAt(index) != EntryState.Loaded)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            TPersistence.CascadeCollections(
                entity,
                inspection.Enter(entity, LoadedMode(index), _loaders)
            );

            // A membership change writes the owner's version, if it has one (ADR-0024).
            inspection.CountOwnerVersionWrite(_isVersioned);
        }
    }

    public override void CascadeCollections(CollectionCascadePass pass)
    {
        // This hot loop deliberately stays separate: a write pass visits every live owner and
        // verifies ownership directly, without inspection dispatch per entry.
        var hasReadOnly = _entries.ReadOnlyCount != 0;

        for (var index = 0; index < _entries.Count; index++)
        {
            var state = _entries.StateAt(index);

            if (state is not (EntryState.New or EntryState.Loaded or EntryState.Removed))
            {
                continue;
            }

            if (state == EntryState.Removed)
            {
                ThrowIfIdentifierAltered(index);
            }

            var entity = _entries.EntityAt(index);

            // Re-entrant SetReadOnly during CascadeCollections or ownership verification (ADR-0032)
            // may flip ReadOnlyCount from 0 to >0 before subsequent entries are visited.
            if (!hasReadOnly && _entries.ReadOnlyCount != 0)
            {
                hasReadOnly = true;
            }

            var mode = state switch
            {
                EntryState.Removed => CascadeMode.Removed,
                EntryState.New => CascadeMode.Added,
                _ => hasReadOnly && _entries.IsReadOnly(index)
                    ? CascadeMode.ReadOnly
                    : CascadeMode.Loaded,
            };

            VerifyOwnershipThrough(index + 1);

            TPersistence.CascadeCollections(
                entity,
                new CollectionCascade(
                    pass,
                    entity,
                    mode,
                    _loaders,
                    index,
                    _loaders.ElementWrites,
                    this
                )
            );
        }
    }

    public override void ResetElementWrites() => _loaders.ElementWrites?.Reset();

    public override void AcceptElementWrites() => _loaders.ElementWrites?.AcceptWrites();

    public override void RejectElementWrites() => _loaders.ElementWrites?.RejectWrites();

    EntityAssociations ICollectionWriteHost.Associations => TPersistence.Associations;

    EntityStatements ICollectionWriteHost.Statements => _statements;

    ICollectionOwnerKey ICollectionWriteHost.OwnerKey => _loaders.OwnerKey!;

    bool ICollectionWriteHost.IsRemovedAt(int entryIndex) =>
        IsRemoved(_entries.StateAt(entryIndex));

    bool ICollectionWriteHost.IsReadOnlyAt(int entryIndex) => ReadOnlyAt(entryIndex);

    void ICollectionWriteHost.ThrowIfIdentifierAltered(int entryIndex) =>
        ThrowIfIdentifierAltered(entryIndex);

    void ICollectionWriteHost.EnsureOwnership(int entryIndex) =>
        _ownership.Ensure(
            _entries.EntityAt(entryIndex),
            TenantAssignment.Verify,
            TenantOperations.WriteBinding
        );

    void ICollectionWriteHost.BindTenant(ParameterSink sink) => _ownership.Bind(sink);

    object ICollectionWriteHost.EntityAt(int entryIndex) => _entries.EntityAt(entryIndex);

    public override bool MarkVersionDue(object owner)
    {
        if (
            !_isVersioned
            || owner is not TEntity entity
            || !TryFindTracked(entity, out var index)
            || _entries.StateAt(index) != EntryState.Loaded
            || ReadOnlyAt(index)
        )
        {
            return false;
        }

        _guards.MarkDue(index);

        return true;
    }

    public override PendingWrite NextWrite(WriteKind kind, int start)
    {
        if (kind == WriteKind.Update)
        {
            return NextUpdate(start);
        }

        if (kind is WriteKind.ElementDelete or WriteKind.ElementInsert)
        {
            return _loaders.ElementWrites is { } elements
                ? elements.NextWrite(kind, start)
                : default;
        }

        if (!MayNeed(kind))
        {
            return default;
        }

        for (var index = start; index < _entries.Count; index++)
        {
            if (NeedsWrite(kind, index, out var write))
            {
                if (kind != WriteKind.Insert)
                {
                    ThrowIfIdentifierAltered(index);
                }

                MarkWriting(kind, index);

                return write;
            }
        }

        return default;
    }

    public override bool HasWrite(WriteKind kind, int start)
    {
        if (kind == WriteKind.Update)
        {
            return FindUpdate(start, out _);
        }

        if (kind is WriteKind.ElementDelete or WriteKind.ElementInsert)
        {
            return _loaders.ElementWrites is { } elements && elements.HasWrite(kind, start);
        }

        if (!MayNeed(kind))
        {
            return false;
        }

        for (var index = start; index < _entries.Count; index++)
        {
            if (NeedsWrite(kind, index, out _))
            {
                return true;
            }
        }

        return false;
    }

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var entity = _entries.EntityAt(write.Index);
        var writer = Writer;

        writer.Ensure(entity, TenantAssignment.Verify, TenantOperations.WriteBinding);

        var sink = new ParameterSink(parameters, binder);

        switch (write.Kind)
        {
            case WriteKind.Insert:
                return PrepareInsert(writer, write.Index, entity, parameters, binder);
            case WriteKind.VersionOnly:
                return writer.Update(entity, default, VersionWrite.Checked, sink);

            case WriteKind.Update:
                return writer.Update(
                    entity,
                    write.Changes,
                    _guards.VersionWriteOf(write.Index),
                    sink
                );

            case WriteKind.Delete:
                // The tracked id, not the entity's: NextWrite already guaranteed they are equal,
                // and Forget clears the entity, which is why the table stores the id.
                return writer.Delete(_entries.IdAt(write.Index), entity, sink);

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(write),
                    write.Kind,
                    "Unknown write kind."
                );
        }
    }

    /// <summary>
    /// Binds the insert of an entity, and appends its owner's key after every mapped column when it is
    /// the child of a key-owning collection (ADR-0019). A key that shares columns with the child is
    /// bound through <see cref="SharedOwnerKeyCheck"/>, which refuses a child whose shared column
    /// holds another value than its owner's key (ADR-0026, Decision 4).
    /// </summary>
    /// <returns>The statement of the insert.</returns>
    private string PrepareInsert(
        EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> writer,
        int index,
        TEntity entity,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        if (_statements.OwnerKey is not { } edge)
        {
            return writer.Insert(entity, new ParameterSink(parameters, binder));
        }

        if (!edge.Owns(entity))
        {
            return writer.InsertUnowned(entity, new ParameterSink(parameters, binder));
        }

        if (edge.SharedOrdinals is null)
        {
            var sink = new ParameterSink(parameters, binder);
            var statement = writer.Insert(entity, sink);

            BindOwnerKey(index, edge, sink);

            return statement;
        }

        // One per insert, so only a composite owner key that shares a column pays for it.
        var check = new SharedOwnerKeyCheck(edge).Start(binder);
        var checkedSink = new ParameterSink(parameters, check);
        var checkedStatement = writer.Insert(entity, checkedSink);

        check.BeginCompared();
        BindOwnerKey(index, edge, checkedSink);

        if (!check.Matches)
        {
            throw check.Refusal(
                edge,
                $"'{entity.GetType().Name}' with identifier '{_entries.IdAt(index)}'"
            );
        }

        return checkedStatement;
    }

    /// <summary>Appends the owner's key to the insert of a key-owning collection's child (ADR-0019), after every mapped column.</summary>
    private void BindOwnerKey(int index, OwnerKeyEdge edge, ParameterSink sink)
    {
        if (!_links.TryBind(index, sink))
        {
            throw UnownedChild(index, edge);
        }
    }

    public override void AcceptWrites() => AcceptWrites(queuedRows: null);

    public override void AcceptWrites(IQueuedRowRegistry? queuedRows)
    {
        RequireReturnedVersions();

        for (var index = 0; _pendingWrites > 0 && index < _entries.Count; index++)
        {
            switch (_entries.StateAt(index))
            {
                case EntryState.Inserting:
                    AcceptReturnedVersion(index);

                    if (_isVersioned && !_isVersionGenerated)
                    {
                        TPersistence.AcceptInsertedVersion(_entries.EntityAt(index));
                    }

                    SettleLoaded(index);
                    _pendingWrites--;

                    break;
                case EntryState.Updating:
                    // The row now holds the next version: the entity moves to it before the
                    // snapshot, so the next update checks the value the database has (ADR-0010).
                    // The owner's guard of the same flush wrote that version: one increment.
                    TPersistence.AdvanceVersion(_entries.EntityAt(index));
                    AcceptReturnedVersion(index);
                    _pendingWrites -= 1 + _guards.PendingWritesOf(index);
                    SettleLoaded(index);

                    break;
                case EntryState.Loaded when _guards.IsWriting(index):
                    TPersistence.AdvanceVersion(_entries.EntityAt(index));
                    AcceptReturnedVersion(index);
                    SettleLoaded(index);
                    _pendingWrites--;

                    break;
                case EntryState.Deleting:
                    var deleted = _entries.EntityAt(index);

                    if (TPersistence.Associations.HasBagsToDetachOnDelete)
                    {
                        TPersistence.CascadeCollections(
                            deleted,
                            new CollectionCascade(
                                UntrackedOwnerCollections.Instance,
                                deleted,
                                CascadeMode.Loaded,
                                _loaders
                            )
                        );
                    }

                    queuedRows?.RemoveEvicted(deleted);
                    _entries.Forget(index);
                    _links.Clear(index);
                    _pendingWrites--;

                    break;
            }
        }
    }

    bool ICollectionOwners.Tracks(object owner) =>
        owner is TEntity entity
        && _entries.TryFindIndex(TPersistence.IdOf(entity), out var index)
        && ReferenceEquals(_entries.EntityAt(index), entity);

    int ICollectionOwners.Collect<TChild>(
        CollectionFieldReader field,
        CollectionLoader<TChild> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    )
    {
        var index = mark;

        for (; index < _entries.Count && owners.Count < limit; index++)
        {
            if (_entries.StateAt(index) == EntryState.Gone)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            if (
                ReferenceEquals(entity, touched)
                || !_entries.IdAt(index).Equals(TPersistence.IdOf(entity))
                || field.Read(entity) is not PersistentBag<TChild> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, loader)
                || !ReferenceEquals(bag.Owner, entity)
                || !_ownership.IsOwned(entity)
            )
            {
                continue;
            }

            owners.Add(entity);
        }

        return index;
    }

    int ICollectionOwners.CollectElements<TElement>(
        ElementCollectionEdge edge,
        ElementCollectionLoader<TElement> loader,
        object touched,
        int mark,
        int limit,
        List<object> owners
    )
    {
        var index = mark;

        for (; index < _entries.Count && owners.Count < limit; index++)
        {
            if (_entries.StateAt(index) == EntryState.Gone)
            {
                continue;
            }

            var entity = _entries.EntityAt(index);

            if (
                ReferenceEquals(entity, touched)
                || !_entries.IdAt(index).Equals(TPersistence.IdOf(entity))
                || edge.ReadField(entity)
                    is not PersistentElementBag<TElement> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, loader)
                || !ReferenceEquals(bag.Owner, entity)
                || !_ownership.IsOwned(entity)
            )
            {
                continue;
            }

            owners.Add(entity);
        }

        return index;
    }

    /// <summary>
    /// Checks, before any entry of this type is settled, that every insert and update about to be
    /// accepted has the version its write returned: a write without it threw before the flush was
    /// accepted, so a missing one is a defect of the execution. Reporting it first keeps this type's
    /// entries as they were, instead of half of them loaded and half pending after the commit.
    /// </summary>
    private void RequireReturnedVersions()
    {
        if (!_isVersionGenerated)
        {
            return;
        }

        for (var index = 0; _pendingWrites > 0 && index < _entries.Count; index++)
        {
            if (
                (
                    _entries.StateAt(index) is EntryState.Inserting or EntryState.Updating
                    || _guards.RequiresReturnedVersion(index)
                ) && !HasReturnedVersion(index)
            )
            {
                throw new InvalidOperationException(
                    $"A write of {typeof(TEntity)} was accepted without the generated version it returned: the execution that sent it did not read versions (ADR-0016)."
                );
            }
        }
    }

    private bool HasReturnedVersion(int index) =>
        _returnedVersions is { } versions && index < versions.Length && versions[index] is not null;

    /// <summary>
    /// A generated version moves to the value its accepted write returned, before the snapshot, and
    /// the slot is emptied so a later flush can never take it for its own.
    /// </summary>
    private void AcceptReturnedVersion(int index)
    {
        if (!_isVersionGenerated)
        {
            return;
        }

        var versions = _returnedVersions!;

        TPersistence.AcceptGeneratedVersion(_entries.EntityAt(index), versions[index]!.Value);
        versions[index] = null;
    }

    /// <summary>Empties the slot of a write that was returned to pending: its value belongs to a flush that failed.</summary>
    private void ForgetReturnedVersion(int index)
    {
        if (_returnedVersions is { } versions && index < versions.Length)
        {
            versions[index] = null;
        }
    }

    public override void RejectWrites()
    {
        // A guard that was due but never found (a failure before or in the guard phase) is forgotten
        // too, though no pending write counts it: nothing stays flagged after a failed flush.
        for (
            var index = 0;
            (_pendingWrites > 0 || _guards.AnyDue) && index < _entries.Count;
            index++
        )
        {
            var state = _entries.StateAt(index);

            if (_guards.Reject(index))
            {
                ForgetReturnedVersion(index);
                _pendingWrites--;
            }

            if (state is EntryState.Inserting or EntryState.Updating or EntryState.Deleting)
            {
                _entries.SetState(index, StateBefore(state));
                ForgetReturnedVersion(index);
                _pendingWrites--;
            }
        }
    }

    /// <summary>
    /// Hydrates a row and gives its lazy references the session's loaders (ADR-0008, Decision 3); an
    /// entity without references does nothing more than <c>Hydrate</c>.
    /// </summary>
    private TEntity Hydrated<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap
    {
        var entity = HydrateRow(reader, columns, id);

        TPersistence.AttachLoaders(entity, _loaders, EntityOrigin.Loaded);

        return entity;
    }

    /// <summary>
    /// Whether a step of the flush cursor can find a write here: the insert and delete steps skip a
    /// tracker with no new or removed entry, which the entry table counts on every state change, so
    /// a clean flush scans the entries once, for the updates (benchmark note 0013).
    /// </summary>
    private bool MayNeed(WriteKind kind) =>
        kind switch
        {
            WriteKind.Insert => _entries.NewCount > 0,
            WriteKind.Delete => _entries.RemovedCount > 0,
            WriteKind.VersionOnly => _guards.AnyDue,
            WriteKind.Update => true,
            _ => false,
        };

    /// <summary>
    /// Finds the next dirty loaded entry without dispatching on write kind or calling
    /// <c>IsReadOnly</c> per entry in the writable-only case, since a clean flush scans only
    /// updates.
    /// </summary>
    private PendingWrite NextUpdate(int start)
    {
        if (!FindUpdate(start, out var write))
        {
            return default;
        }

        ThrowIfIdentifierAltered(write.Index);
        Mark(write.Index, EntryState.Updating);

        return write;
    }

    /// <summary>
    /// Finds the next dirty loaded entry without dispatching on write kind or calling
    /// <c>IsReadOnly</c> per entry in the writable-only case. The two-loop split is intentional
    /// to avoid a per-entry <c>IsReadOnly</c> check while <c>ReadOnlyCount == 0</c>, checking
    /// <c>ReadOnlyCount != 0</c> after <c>Changes</c> to switch to the checked loop if user code
    /// calls <c>SetReadOnly</c> re-entrantly (ADR-0032).
    /// </summary>
    private bool FindUpdate(int start, out PendingWrite write)
    {
        var count = _entries.Count;

        if (_entries.ReadOnlyCount == 0)
        {
            for (var index = start; index < count; index++)
            {
                if (_entries.StateAt(index) != EntryState.Loaded)
                {
                    continue;
                }

                var changes = TPersistence.Changes(
                    _entries.EntityAt(index),
                    in _entries.SnapshotAt(index)
                );

                // A mapped getter may call SetReadOnly re-entrantly (ADR-0032): re-check this
                // entry and continue subsequent entries on the read-only-checked loop.
                if (_entries.ReadOnlyCount != 0)
                {
                    if (!_entries.IsReadOnly(index) && !changes.IsEmpty)
                    {
                        write = new PendingWrite(this, index, WriteKind.Update, changes);

                        return true;
                    }

                    start = index + 1;

                    break;
                }

                if (!changes.IsEmpty)
                {
                    write = new PendingWrite(this, index, WriteKind.Update, changes);

                    return true;
                }
            }

            if (_entries.ReadOnlyCount == 0)
            {
                write = default;

                return false;
            }
        }

        for (var index = start; index < count; index++)
        {
            if (_entries.StateAt(index) != EntryState.Loaded || _entries.IsReadOnly(index))
            {
                continue;
            }

            var changes = TPersistence.Changes(
                _entries.EntityAt(index),
                in _entries.SnapshotAt(index)
            );

            // A mapped getter may call SetReadOnly on this entry re-entrantly (ADR-0032).
            if (!_entries.IsReadOnly(index) && !changes.IsEmpty)
            {
                write = new PendingWrite(this, index, WriteKind.Update, changes);

                return true;
            }
        }

        write = default;

        return false;
    }

    /// <summary>
    /// Decides whether an entry needs a write of a non-update kind, without marking it: the one
    /// decision behind both <see cref="NextWrite"/> and the lookahead of <see cref="HasWrite"/>, so
    /// they cannot diverge. Updates use <see cref="FindUpdate"/> directly.
    /// </summary>
    private bool NeedsWrite(WriteKind kind, int index, out PendingWrite write)
    {
        Debug.Assert(kind != WriteKind.Update);

        var state = _entries.StateAt(index);

        switch (kind)
        {
            case WriteKind.Insert when state == EntryState.New:
                write = new PendingWrite(this, index, WriteKind.Insert, default);

                return true;
            case WriteKind.Delete when state == EntryState.Removed:
                write = new PendingWrite(this, index, WriteKind.Delete, default);

                return true;
            case WriteKind.VersionOnly when _guards.NeedsGuard(index, state):
                write = new PendingWrite(this, index, WriteKind.VersionOnly, default);

                return true;
            default:
                write = default;

                return false;
        }
    }

    /// <summary>
    /// Refuses to update or delete an entity whose identifier changed since it was tracked, as
    /// NHibernate does: the row to write is the one it was tracked with, not whichever row the new
    /// identifier names. The caller checks only the entries it is about to write.
    /// </summary>
    private void ThrowIfIdentifierAltered(int index)
    {
        var tracked = _entries.IdAt(index);
        var current = TPersistence.IdOf(_entries.EntityAt(index));

        if (!EqualityComparer<TId>.Default.Equals(tracked, current))
        {
            throw IdentifierAltered(tracked, current);
        }
    }

    /// <summary>
    /// Refuses to delete an instance the session already tracks under another identifier: the miss
    /// of the identifier lookup would otherwise track it twice and delete someone else's row. Only
    /// the untracked-delete path scans; <c>Add</c> does not, because a duplicate there fails as a
    /// visible key violation on insert (ADR-0007).
    /// </summary>
    private void ThrowIfAlteredInstance(TEntity entity, TId current)
    {
        if (_entries.TryFindInstance(entity, out var index))
        {
            throw IdentifierAltered(_entries.IdAt(index), current);
        }
    }

    /// <summary>
    /// Tracks a delete of an instance the session never loaded. The entry has no snapshot: it
    /// reaches <see cref="EntryState.Loaded"/> only through <c>MarkLoaded</c>, which captures one, so
    /// it allocates no snapshot array either.
    /// </summary>
    private void TrackUnseenRemoved(TId id, TEntity entity)
    {
        // The delete cascade reads the collections of an instance this session did not hydrate: they
        // are uninitialized, so it loads the children the database holds by the owner's key whatever
        // the domain's list held, and a bag of another session is replaced by one of this session, so
        // the cascade never loads through, or mutates, a session that is not this one.
        //
        // The caller may know only the identifier, so an unset tenant is accepted and becomes the
        // session's: the DELETE binds the session's tenant and checks the row it affected, so the
        // row of another tenant is never deleted (ADR-0013, Decision 6). A target it holds must
        // already be owned: a delete waits for no Add.
        Admit(entity, EntityOrigin.Unseen, TenantAssignment.AcceptUnset, TenantOperations.Delete);

        var index = _entries.AddRemoved(id, entity);

        _entries.MarkUnseen(index);

        if (!IsMutable)
        {
            // Every instance of a type mapped Mutable(false) is read-only, this one too once an
            // Add cancels its delete (ADR-0032, Decision 7).
            _entries.MarkReadOnly(index);
        }
    }

    /// <summary>
    /// Admits an instance the session does not track, before its entry exists, in the one order
    /// that keeps a refusal harmless (ADR-0013, Decision 4): ownership is checked, which writes
    /// nothing, so an entity of another tenant is refused before its bags are adopted; the loaders
    /// are attached, which can refuse the entity too (a list shared with another owner); and only
    /// then is an unset tenant filled, which refuses nothing. A refused Add or Delete therefore
    /// tracks nothing and fills nothing.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <param name="origin">How the instance reaches the session: added, or deleted unseen.</param>
    /// <param name="accepted">What the check accepts as not owned yet; it includes an unset tenant on the instance.</param>
    /// <param name="operation">The operation, for ownership diagnostics.</param>
    private void Admit(
        TEntity entity,
        EntityOrigin origin,
        TenantAssignment accepted,
        string operation
    )
    {
        _ownership.Ensure(entity, accepted, operation);
        TPersistence.AttachLoaders(entity, _loaders, origin);
        _ownership.Fill(entity);
    }

    /// <summary>Whether a Delete of the entry only cancels an Add that was never flushed.</summary>
    private bool TakesBackPendingAdd(int index) =>
        _entries.StateAt(index) == EntryState.New && !_entries.IsUnseen(index);

    /// <summary>
    /// Takes back the insert of a new entry. An entry that is new only because a delete of an
    /// instance the session never saw was cancelled goes back to that delete: its row may exist.
    /// </summary>
    /// <returns><see langword="true"/> when the entry was forgotten.</returns>
    private bool ForgetOrReturnToUnseenDelete(int index)
    {
        if (_entries.IsUnseen(index))
        {
            // Add wrapped the domain's list as an initialized bag: the delete cascade needs the
            // uninitialized one again, to load the children the database holds.
            TPersistence.AttachLoaders(_entries.EntityAt(index), _loaders, EntityOrigin.Unseen);
            _entries.SetState(index, EntryState.Removed);

            return false;
        }

        _entries.Forget(index);
        _links.Clear(index);

        return true;
    }

    /// <summary>
    /// Cancels a pending delete: the entry is loaded again, or new when the session never saw the
    /// instance, so the flush inserts it and a row that still exists fails loudly.
    /// </summary>
    private void CancelDelete(int index)
    {
        if (!_entries.IsUnseen(index))
        {
            _entries.SetState(index, EntryState.Loaded);

            return;
        }

        // An instance the session never saw was never attached: it becomes an added entity, so its
        // collections are wrapped as Add wraps them (ADR-0009, Decision 2).
        // Attached first: a refused collection leaves the delete pending.
        TPersistence.AttachLoaders(_entries.EntityAt(index), _loaders, EntityOrigin.Added);
        _entries.MarkNew(index);
    }

    private void Mark(int index, EntryState state)
    {
        _entries.SetState(index, state);
        _pendingWrites++;
    }

    /// <summary>
    /// Marks an entry as being written by a write of <paramref name="kind"/>. A guard changes no
    /// state: the entry stays loaded, so its column update still sees only its own changes.
    /// </summary>
    private void MarkWriting(WriteKind kind, int index)
    {
        if (kind != WriteKind.VersionOnly)
        {
            Mark(index, StateWhileWriting(kind));

            return;
        }

        _guards.StartWriting(index);
        _pendingWrites++;
    }

    /// <summary>
    /// The miss of <see cref="MaterializeStaged{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/>: a duplicate row of the call gives the staged
    /// instance; a new row is hydrated, then the identity map is probed again, because a converter
    /// may have added the row's key while it hydrated, and only then staged, without calling
    /// <c>Capture</c> when the call reads read-only or the type is mapped <c>Mutable(false)</c>.
    /// </summary>
    private TEntity Stage<TColumns>(
        StagedEntities<TEntity, TId, TSnapshot> staged,
        DbDataReader reader,
        TColumns columns,
        TId id,
        EntityTracking tracking,
        out bool added
    )
        where TColumns : struct, IColumnMap
    {
        if (staged.TryFind(id, out var duplicate))
        {
            added = false;

            return duplicate;
        }

        var entity = Hydrated(reader, columns, id);

        if (_entries.TryFindIndex(id, out _))
        {
            throw AlreadyTracked(id);
        }

        if (AddsReadOnly(tracking))
        {
            staged.AddReadOnly(id, entity);
        }
        else
        {
            staged.Add(id, entity, TPersistence.Capture(entity));
        }

        added = true;

        return entity;
    }

    private StagedEntities<TEntity, TId, TSnapshot> OpenSet() =>
        _staged is { IsOpen: true } open
            ? open
            : throw new InvalidOperationException("No staging set is open to publish.");

    /// <summary>A staged key is reserved while its query call is open (ADR-0006, Decision 9).</summary>
    private void ThrowIfStaged(TId id, string action)
    {
        if (_staged is { IsOpen: true } staged && staged.Contains(id))
        {
            throw new InvalidOperationException(
                $"An instance of '{typeof(TEntity).FullName}' with identifier '{id}' is being read by a query of this session; {action} it after the query returns."
            );
        }
    }

    private static bool IsRemoved(EntryState state) =>
        state is EntryState.Removed or EntryState.Deleting;

    private static InvalidOperationException BeingWritten(TId id, string action) =>
        new(
            $"The '{typeof(TEntity).FullName}' with identifier '{id}' is being written by a flush; {action} it after the flush returns."
        );

    private static InvalidOperationException IdentifierAltered(TId tracked, TId current) =>
        new(
            $"The identifier of an instance of '{typeof(TEntity).FullName}' was altered from '{tracked}' to '{current}'."
        );

    private static InvalidOperationException MarkedForDeletion(TId id) =>
        new(
            $"An instance of '{typeof(TEntity).FullName}' with identifier '{id}' is marked for deletion; flush before adding another instance with this identifier."
        );

    private static WrongClassException WrongClass(
        Type expectedType,
        TId id,
        object? discriminatorValue
    ) => new(typeof(TEntity), expectedType, id, discriminatorValue);

    private static InvalidOperationException AlreadyTracked(TId id) =>
        new(
            $"Another instance of '{typeof(TEntity).FullName}' with identifier '{id}' is already tracked by this session."
        );

    private static EntryState StateWhileWriting(WriteKind kind) =>
        kind switch
        {
            WriteKind.Insert => EntryState.Inserting,
            WriteKind.Update => EntryState.Updating,
            WriteKind.Delete => EntryState.Deleting,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown write kind."),
        };

    private static EntryState StateBefore(EntryState writing) =>
        writing switch
        {
            EntryState.Inserting => EntryState.New,
            EntryState.Updating => EntryState.Loaded,
            EntryState.Deleting => EntryState.Removed,
            _ => throw new ArgumentOutOfRangeException(
                nameof(writing),
                writing,
                "Not a state of a write in progress."
            ),
        };
}
