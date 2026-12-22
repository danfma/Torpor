using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// Thin type-invariant adapter over a table-per-hierarchy root tracker (ADR-0034, §4.1).
/// It owns no entry table and is never placed in <see cref="FlushOrder"/>; every operation
/// delegates to the single root tracker while enforcing pre-mutation subtype checks on reads.
/// </summary>
internal sealed class SubtypeTracker<TRoot, TSub, TId> : EntityTracker<TSub, TId>
    where TRoot : class
    where TSub : class, TRoot
    where TId : notnull, IEquatable<TId>
{
    private readonly EntityTracker<TRoot, TId> _root;

    public SubtypeTracker(EntityTracker<TRoot, TId> root)
        : base(root.FlushRank)
    {
        ArgumentNullException.ThrowIfNull(root);

        _root = root;
    }

    private IRootSubtypeTracker<TRoot, TId> RootSubtype => (IRootSubtypeTracker<TRoot, TId>)_root;

    public override IEntityStaging StagingTarget => _root;

    public override bool RequiresMembershipVerification => _root.RequiresMembershipVerification;

    public override AssociationLoaders Loaders => _root.Loaders;

    public override bool HasCollections => _root.HasCollections;

    public override bool IsOwnedChild => _root.IsOwnedChild;

    public override int TrackedCount => _root.TrackedCount;

    public override TrackerFootprint Footprint => _root.Footprint;

    public override bool HasGeneratedVersion => _root.HasGeneratedVersion;

    public override bool IsVersioned => _root.IsVersioned;

    public override bool IsMutableType => _root.IsMutableType;

    public override bool IsWriting => _root.IsWriting;

    public override bool IsReadOnly(TSub entity) => _root.IsReadOnly(entity);

    public override void SetReadOnly(TSub entity, bool readOnly) =>
        _root.SetReadOnly(entity, readOnly);

    public override bool ReadOnlyAt(int index) => _root.ReadOnlyAt(index);

    public override bool Promotes(int index, ReadMode mode) => _root.Promotes(index, mode);

    public override void EnsurePromotable(int index) => _root.EnsurePromotable(index);

    public override void Promote(int index) => _root.Promote(index);

    public override void Add(TSub entity) => _root.Add(entity);

    public override void BindTenant(ParameterSink sink) => _root.BindTenant(sink);

    public override EntityStanding EntryOf(TSub entity, out int index) =>
        _root.EntryOf(entity, out index);

    public override void PrepareLock(
        int index,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => _root.PrepareLock(index, rowLock, command, binder);

    public override StaleObjectStateException StaleAt(int index) => _root.StaleAt(index);

    public override object IdentifierAt(int index) => _root.IdentifierAt(index);

    public override void PrepareIncrement(int index, DbCommand command, IParameterBinder binder) =>
        _root.PrepareIncrement(index, command, binder);

    public override void EnsureIdentifierUnaltered(int index) =>
        _root.EnsureIdentifierUnaltered(index);

    public override void AcceptIncrement(int index, IncrementOutcome outcome) =>
        _root.AcceptIncrement(index, outcome);

    public override bool Delete(TSub entity) => _root.Delete(entity);

    public override void CascadeForgotten(TSub entity, CollectionCascadePass pass) =>
        _root.CascadeForgotten(entity, pass);

    public override bool Contains(TSub entity) => _root.Contains(entity);

    public override void Evict(TSub entity, EntityEviction eviction) =>
        _root.Evict(entity, eviction);

    public override EntityStanding StandingOf(TSub entity) => _root.StandingOf(entity);

    public override void EnsureMembership(TSub entity, string operation) =>
        _root.EnsureMembership(entity, operation);

    public override bool HasValidMembership(TSub entity) => _root.HasValidMembership(entity);

    public override object? OwnerOf(TSub entity) => _root.OwnerOf(entity);

    public override object IdentifierOf(TSub entity) => _root.IdentifierOf(entity);

    public override bool WasDeletedUnseen(TSub entity) => _root.WasDeletedUnseen(entity);

    public override bool TryLinkOwner(
        TSub entity,
        object owner,
        ICollectionOwnerKey key,
        out object? linked
    ) => _root.TryLinkOwner(entity, owner, key, out linked);

    public override TId IdOf(TSub entity) => _root.IdOf(entity);

    public override bool TryFind(TId id, ReadMode mode, out TSub? entity) =>
        RootSubtype.TryFindAs(id, mode, out entity);

    public override bool TryFind(TId id, out TSub? entity) => RootSubtype.TryFindAs(id, out entity);

    public override bool TryFindStaged(TId id, [MaybeNullWhen(false)] out TSub entity) =>
        RootSubtype.TryFindStagedAs(id, out entity);

    public override void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder) =>
        _root.PrepareSelectById(id, command, binder);

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    ) => _root.PrepareSelectByKeys(keys, command, binder);

    public override void PrepareSelectByIdLocked(
        TId id,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    ) => _root.PrepareSelectByIdLocked(id, rowLock, command, binder);

    public override TSub? Load(DbDataReader reader, TId requestedId, ReadMode mode) =>
        RootSubtype.LoadAs<TSub>(reader, requestedId, mode);

    public override TSub? LoadLocked(DbDataReader reader, TId requestedId, ReadMode mode) =>
        RootSubtype.LoadLockedAs<TSub>(reader, requestedId, mode);

    public override TSub Materialize<TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    ) => RootSubtype.MaterializeAs<TSub, TColumns>(reader, columns, refresh, mode, out added);

    public override TSub MaterializeLocked<TColumns>(
        DbDataReader reader,
        TColumns columns,
        ReadMode mode,
        out int? stale
    ) => RootSubtype.MaterializeLockedAs<TSub, TColumns>(reader, columns, mode, out stale);

    public override TSub MaterializeStaged<TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    ) => RootSubtype.MaterializeStagedAs<TSub, TColumns>(reader, columns, refresh, mode, out added);

    public override void OpenStaging() => _root.OpenStaging();

    public override void DropStaged() => _root.DropStaged();

    public override void PublishStaged() => _root.PublishStaged();

    public override void ThrowIfUnpublishable() => _root.ThrowIfUnpublishable();

    public override void PublishValidated() => _root.PublishValidated();

    public override PendingWrite NextWrite(WriteKind kind, int start) => throw NotInFlushOrder();

    public override bool HasWrite(WriteKind kind, int start) => throw NotInFlushOrder();

    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    ) => throw NotInFlushOrder();

    public override void AcceptWrites() => throw NotInFlushOrder();

    public override void RejectWrites() => throw NotInFlushOrder();

    private static NotSupportedException NotInFlushOrder() =>
        new(
            $"SubtypeTracker<{typeof(TRoot).Name}, {typeof(TSub).Name}> is never placed in FlushOrder; writes run through the root tracker."
        );
}
