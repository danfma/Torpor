using System;
using System.Data.Common;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

// The read-only mode of a tracker's entries (ADR-0032): reading and changing it, the identity-map
// hit that promotes an entry, and how a loaded row, a cascade and an accepted write take it.
internal abstract partial class EntityTracker<TEntity>
{
    /// <summary>Tells whether a tracked instance is read-only (ADR-0032, Decision 1).</summary>
    /// <param name="entity">The instance, tracked by this tracker, marked for deletion or not.</param>
    /// <returns><see langword="true"/> if the instance keeps no snapshot.</returns>
    /// <exception cref="InvalidOperationException">The instance is not tracked.</exception>
    public abstract bool IsReadOnly(TEntity entity);

    /// <summary>
    /// Changes the mode of a tracked instance (ADR-0032, Decision 5): read-only drops its snapshot;
    /// writable verifies its tenant, then captures its current state as the snapshot, so a change
    /// made while it was read-only is not written. Setting the mode it has does nothing.
    /// </summary>
    /// <param name="entity">The instance, tracked by this tracker, marked for deletion or not.</param>
    /// <param name="readOnly"><see langword="true"/> for read-only.</param>
    /// <exception cref="InvalidOperationException">The instance is not tracked, or a flush is writing it, its owner guard included (ADR-0024).</exception>
    public abstract void SetReadOnly(TEntity entity, bool readOnly);

    /// <summary>
    /// Gets whether the type can be written: <see langword="false"/> for a type mapped
    /// <c>Mutable(false)</c>, whose every instance is read-only (ADR-0032, Decision 7).
    /// </summary>
    public abstract bool IsMutableType { get; }

    /// <summary>Tells whether an entry is read-only; one integer read for a type that has none.</summary>
    /// <param name="index">The entry.</param>
    /// <returns><see langword="true"/> if the entry keeps no snapshot.</returns>
    public abstract bool ReadOnlyAt(int index);

    /// <summary>
    /// Tells whether a hit of a call promotes its entry: the call is an explicit writable read and
    /// the entry is loaded read-only, of a type that is not mapped <c>Mutable(false)</c>, which is
    /// never promoted (ADR-0032, Decisions 5 and 7). One integer read for a type that has no
    /// read-only entry.
    /// </summary>
    /// <param name="index">The entry the call found.</param>
    /// <param name="mode">How the call reads.</param>
    /// <returns><see langword="true"/> if the call makes the entry writable.</returns>
    public abstract bool Promotes(int index, ReadMode mode);

    /// <summary>
    /// Verifies that an entry can be promoted, before anything changes and, for a call that will
    /// promote it once its statement succeeded, before that statement is sent (ADR-0032, Decision 5,
    /// step 1): a locked <c>Get</c> promotes only after its statement, <c>LockMode.Force</c> after
    /// its increment, but must not lock or write a row for an instance it cannot promote. Its tenant is verified, and its owning many-to-many fields
    /// (ADR-0035).
    /// </summary>
    /// <param name="index">The entry.</param>
    /// <exception cref="TenantMismatchException">The instance belongs to another tenant; it stays read-only.</exception>
    /// <exception cref="InvalidOperationException">An owning many-to-many field holds a replaced list; the instance stays read-only.</exception>
    public abstract void EnsurePromotable(int index);

    /// <summary>
    /// Makes a read-only loaded entry writable, refreshing nothing (ADR-0032, Decision 5): a locked
    /// <c>Get</c> calls it once its lock has verified the row, so a stale row promotes nothing.
    /// </summary>
    /// <param name="index">The entry, which <see cref="Promotes"/> answered for.</param>
    /// <exception cref="TenantMismatchException">The instance belongs to another tenant; it stays read-only.</exception>
    public abstract void Promote(int index);

    /// <summary>
    /// The refusal of <c>IsReadOnly</c> and <c>SetReadOnly</c> for an instance the session does not
    /// track (ADR-0032, Decision 1), the one message of both the session and the tracker.
    /// </summary>
    /// <param name="id">The instance's identifier, when the tracker can read it.</param>
    /// <returns>The exception to throw.</returns>
    public static InvalidOperationException HasNoMode(object? id) =>
        new(
            $"The instance of '{typeof(TEntity).FullName}'{(id is null ? null : $" with identifier '{id}'")} is not tracked by this session, so it has no read-only mode. "
                + "Load it or add it first."
        );
}

internal sealed partial class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
{
    public override bool IsReadOnly(TEntity entity) => _entries.IsReadOnly(IndexOfTracked(entity));

    public override void SetReadOnly(TEntity entity, bool readOnly)
    {
        if (TPersistence.Shape.DiscriminatorOrdinal >= 0)
        {
            _ = TPersistence.TypeTagOf(entity);
        }

        var index = IndexOfTracked(entity);
        var state = _entries.StateAt(index);

        // A loaded owner whose guard or element writes the flush is writing (ADR-0024, ADR-0036) is
        // being written too, so the writes of its bags cannot drift apart mid-flush.
        if (
            state is EntryState.Inserting or EntryState.Updating or EntryState.Deleting
            || _guards.IsWriting(index)
            || _loaders.ElementWrites?.IsWriting(index) == true
        )
        {
            throw TrackingRefusals<TEntity, TId>.BeingWritten(
                _entries.IdAt(index),
                "change the read-only mode of"
            );
        }

        if (!readOnly && !IsMutable)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).FullName}' with identifier '{_entries.IdAt(index)}' cannot be made writable: its type is mapped Mutable(false), so every instance is read-only (ADR-0032, Decision 7). "
                    + "Map it without Mutable(false) to update it through the session, or change its row with a native ExecuteUpdate."
            );
        }

        if (_entries.IsReadOnly(index) == readOnly)
        {
            return;
        }

        if (readOnly)
        {
            _entries.MarkReadOnly(index);

            return;
        }

        if (state is EntryState.New || _entries.IsUnseen(index))
        {
            // No row state to compare with: an insert takes the snapshot when the flush accepts it,
            // and a delete of an instance the session never saw needs none.
            _entries.MarkWritable(index);

            return;
        }

        Promote(index);
    }

    public override bool IsMutableType => IsMutable;

    public override bool ReadOnlyAt(int index) =>
        _entries.ReadOnlyCount != 0 && _entries.IsReadOnly(index);

    public override bool Promotes(int index, ReadMode mode) =>
        mode.Promotes
        && ReadOnlyAt(index)
        && IsMutable
        && _entries.StateAt(index) == EntryState.Loaded;

    public override void EnsurePromotable(int index)
    {
        var entity = _entries.EntityAt(index);

        _ownership.Ensure(entity, TenantAssignment.Verify, TenantOperations.Promote);

        if (TPersistence.Associations.OwnsJoinTables)
        {
            TPersistence.CascadeCollections(
                entity,
                UnknownLinksRefusal.Enter(entity, _loaders, host: this)
            );
        }
    }

    /// <summary>A promotion that refreshes nothing: <c>Get</c>'s hit, a locked <c>Get</c> once its lock verified the row, and <c>SetReadOnly(entity, false)</c>.</summary>
    public override void Promote(int index) =>
        Promote(index, reader: null, default(OrderedColumns), EntityRefresh.None);

    /// <summary>Finds the entry of a tracked instance, by its identifier or by reference, or refuses an instance this tracker does not hold.</summary>
    private int IndexOfTracked(TEntity entity) =>
        TryFindTracked(entity, out var index) || _entries.TryFindInstance(entity, out index)
            ? index
            : throw HasNoMode(TPersistence.IdOf(entity));

    /// <summary>
    /// A row of a call that found its entry tracked: the entry is refreshed as the call says, and
    /// promoted around that refresh when the call's mode promotes it (ADR-0032, Decision 5).
    /// </summary>
    private void Hit<TColumns>(
        int index,
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        bool verifyTypeTag = true
    )
        where TColumns : struct, IColumnMap
    {
        if (Promotes(index, mode))
        {
            Promote(index, reader, columns, refresh, verifyTypeTag);

            return;
        }

        if (
            verifyTypeTag
            && TPersistence.Shape.DiscriminatorOrdinal >= 0
            && refresh == EntityRefresh.Version
            && _entries.StateAt(index) is EntryState.Loaded or EntryState.Removed
        )
        {
            VerifyRowTypeTag(index, _entries.IdAt(index), reader, columns);
        }

        RefreshTracked(index, reader, columns, refresh);
    }

    /// <summary>
    /// Makes a read-only loaded entry writable, in ADR-0032 Decision 5's order, so the snapshot
    /// describes the instance as the call returns it: the tenant the ownership scan skipped while
    /// the entry was read-only is verified, and no owning many-to-many holds a replaced list
    /// (ADR-0035) (a refusal fails the call and leaves it read-only); the
    /// row's discriminator is verified on TPH hits before mutating anything; the row's refresh is
    /// applied; the snapshot is captured and the flag cleared; and the owner's collections take
    /// their current membership as their baseline, so a change made to them while it was read-only
    /// is not written either (Decision 5).
    /// </summary>
    private void Promote<TColumns>(
        int index,
        DbDataReader? reader,
        TColumns columns,
        EntityRefresh refresh,
        bool verifyTypeTag = true
    )
        where TColumns : struct, IColumnMap
    {
        var entity = _entries.EntityAt(index);

        EnsurePromotable(index);

        if (reader is not null)
        {
            if (
                verifyTypeTag
                && TPersistence.Shape.DiscriminatorOrdinal >= 0
                && _entries.StateAt(index) == EntryState.Loaded
            )
            {
                VerifyRowTypeTag(index, _entries.IdAt(index), reader, columns);
            }

            RefreshTracked(index, reader, columns, refresh);
        }

        _entries.MarkWritable(index, TPersistence.Capture(entity));

        if (_hasCollections)
        {
            TPersistence.CascadeCollections(entity, CollectionBaseline.Enter(entity, _loaders));
        }
    }

    /// <summary>
    /// Tells whether a call that reads in <paramref name="tracking"/> tracks the rows it adds
    /// read-only: when it asked to, or when the type is mapped <c>Mutable(false)</c>, whose rows are
    /// read-only whatever the call asked (ADR-0032, Decisions 3 and 7). The one decision of a loaded
    /// row's mode, staged or not.
    /// </summary>
    private static bool AddsReadOnly(EntityTracking tracking) =>
        tracking == EntityTracking.ReadOnly || !IsMutable;

    /// <summary>
    /// Appends a loaded entry to the identity map in the call's tracking: read-only without a
    /// snapshot, or writable with the snapshot of its state as read (ADR-0032, Decision 3).
    /// </summary>
    private void AppendLoaded(TId id, TEntity entity, EntityTracking tracking)
    {
        if (AddsReadOnly(tracking))
        {
            _entries.AddReadOnly(id, entity);

            return;
        }

        _entries.AddLoaded(id, entity, TPersistence.Capture(entity));
    }

    /// <summary>How the cascade visits a loaded owner: a read-only one only has its collections checked (ADR-0032, Decision 4).</summary>
    private CascadeMode LoadedMode(int index) =>
        ReadOnlyAt(index) ? CascadeMode.ReadOnly : CascadeMode.Loaded;

    /// <summary>
    /// Marks an accepted entry loaded: a writable one with the snapshot of the state written; a
    /// read-only one, a new entity made read-only by <c>SetReadOnly(true)</c> or of a type mapped
    /// <c>Mutable(false)</c> and then inserted, without any, so it stays read-only (ADR-0032,
    /// Decisions 2 and 7). Neither allocates the snapshot
    /// array here: an entry that became new allocated it already.
    /// </summary>
    private void SettleLoaded(int index)
    {
        if (ReadOnlyAt(index))
        {
            _entries.MarkLoaded(index);

            return;
        }

        _entries.MarkLoaded(index, TPersistence.Capture(_entries.EntityAt(index)));
    }
}
