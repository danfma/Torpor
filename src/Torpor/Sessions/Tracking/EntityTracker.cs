using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Diagnostics;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The per-session state of one entity type, as the flush sees it: a CPU-only core that finds the
/// pending writes and prepares their commands, so the sync and async flushes differ only in how
/// they execute them.
/// </summary>
/// <remarks>
/// A flush calls <see cref="NextWrite"/> and <see cref="PrepareWrite"/> for each pending write,
/// kind by kind (inserts, updates, deletes), executes it (alone, or in one batch with the others),
/// and then calls <see cref="AcceptWrites"/> once every write succeeded, or
/// <see cref="RejectWrites"/> if one failed, so the same changes are written by the next flush.
/// After the first write, it calls <see cref="HasWrite"/> to learn, before executing anything,
/// whether that write is the only one.
/// </remarks>
internal abstract class EntityTracker : ICollectionOwnership
{
    /// <summary>
    /// Initializes the tracker with its place in a flush.
    /// </summary>
    /// <param name="flushRank">See <see cref="FlushRank"/>.</param>
    protected EntityTracker(int flushRank) => FlushRank = flushRank;

    /// <summary>
    /// Gets where this entity type stands in a flush (ADR-0007, Decision 4): types with a lower rank
    /// are inserted and updated before higher ones and deleted after them, so a type that others
    /// reference ranks below them. Ranks come from the graph of associations (ADR-0008, Decision 6),
    /// so they order types linked by foreign keys; equal ranks keep the order the trackers were
    /// created in for inserts and updates, and use it in reverse for deletes, which is only a
    /// tie-break between unrelated types.
    /// </summary>
    public int FlushRank { get; }

    /// <summary>Finds the next entry that needs a write of a kind and marks it as being written.</summary>
    /// <param name="kind">The kind of write to find: an insert, an update or a delete.</param>
    /// <param name="start">The entry index to start from.</param>
    /// <returns>The write, or <c>default</c> when no entry at or after <paramref name="start"/> needs one.</returns>
    public abstract PendingWrite NextWrite(WriteKind kind, int start);

    /// <summary>Tells whether an entry needs a write of a kind, without marking it.</summary>
    /// <param name="kind">The kind of write to find: an insert, an update or a delete.</param>
    /// <param name="start">The entry index to start from.</param>
    /// <returns><see langword="true"/> if an entry at or after <paramref name="start"/> needs a write of that kind.</returns>
    public abstract bool HasWrite(WriteKind kind, int start);

    /// <summary>
    /// Binds the parameters of a pending write and returns its statement, for a command or for one
    /// command of a batch alike.
    /// </summary>
    /// <param name="write">The write <see cref="NextWrite"/> returned.</param>
    /// <param name="parameters">The parameters of a new command, still empty.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    /// <returns>The statement, to set as the command's text.</returns>
    public abstract string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    );

    /// <summary>
    /// Gets whether the entity type is the child of a key-owning collection (ADR-0019): its new
    /// entries must be linked to an owner before the flush writes anything.
    /// </summary>
    public virtual bool IsOwnedChild => false;

    /// <summary>Throws when a new entry of a key-owning collection's child is in no owner's collection; does nothing for any other type.</summary>
    /// <exception cref="InvalidOperationException">A new child has no owner.</exception>
    public virtual void VerifyOwnerLinks() { }

    /// <summary>
    /// Forgets the owner of every new entry, so the next cascade pass links again the children that
    /// are still in a collection (a failed flush leaves new children linked by a pass whose flush wrote nothing).
    /// </summary>
    public virtual void ResetNewOwnerLinks() { }

    /// <summary>
    /// Throws <see cref="StaleObjectStateException"/> when a write the execution sent affected no row
    /// and <see cref="WriteKindExtensions.ChecksRows"/> holds for it, and an <see cref="InvalidOperationException"/> when
    /// the provider reported no row count (a negative one) for such a write; otherwise does nothing.
    /// </summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="affected">The rows the statement affected.</param>
    /// <exception cref="StaleObjectStateException">The checked write found no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The provider did not report affected rows for the checked write (a contract violation).
    /// </exception>
    public virtual void VerifyAffected(in PendingWrite write, int affected) { }

    /// <summary>Gets the entities this tracker tracks now (forgotten ones excluded), for the flush instrument (ADR-0028).</summary>
    public virtual int TrackedCount => 0;

    /// <summary>
    /// Gets the slots of the entry table, forgotten ones included until a compaction (ADR-0031,
    /// Decision 6). Read by tests only, to see a compaction happen.
    /// </summary>
    public virtual int EntrySlots => 0;

    /// <summary>
    /// Gets the length of the snapshot array, 0 while no entry needed a snapshot (ADR-0032, Decision 2).
    /// Read by tests only, to see that a type whose entries are all read-only never allocates it.
    /// </summary>
    public virtual int SnapshotCapacity => 0;

    /// <summary>
    /// Gets whether the entity type has a version the database generates (ADR-0016), so a flush that
    /// writes it must read the versions its writes return.
    /// </summary>
    public virtual bool HasGeneratedVersion => false;

    /// <summary>
    /// Gets whether the entity type has a version of any kind (ADR-0010, ADR-0016): the only types
    /// whose version <see cref="LockMode.Force"/> can increment.
    /// </summary>
    public virtual bool IsVersioned => false;

    /// <summary>
    /// Tells whether a write returns the generated version it stored (<c>RETURNING</c>): an insert or
    /// an update of a type with a generated version. A delete returns nothing.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> if the execution must read a version for this kind.</returns>
    public virtual bool ReturnsVersion(WriteKind kind) => false;

    /// <summary>
    /// Takes the outcome of a write for which <see cref="ReturnsVersion"/> holds, after
    /// <see cref="VerifyAffected"/> for the same write, so a stale update has already thrown. It keeps the
    /// returned version until the flush is accepted.
    /// </summary>
    /// <param name="write">The write that was sent.</param>
    /// <param name="affected">The rows the statement affected.</param>
    /// <param name="returned">Whether the statement returned a row with exactly one field.</param>
    /// <param name="version">The version in that row.</param>
    /// <exception cref="InvalidOperationException">The write returned no version (a contract violation).</exception>
    public virtual void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) { }

    /// <summary>
    /// Gets whether the entity type owns collections, so a flush's cascade pass visits its entities
    /// (ADR-0009, Decision 5). A type without collections is never visited and pays nothing.
    /// </summary>
    public virtual bool HasCollections => false;

    /// <summary>Starts a fresh ownership scan for this flush, including cascade rounds.</summary>
    public virtual void BeginFlush() { }

    /// <summary>Verifies every live entry once, including entries a cascade admitted.</summary>
    public virtual void VerifyOwnership() { }

    /// <summary>Queries ownership refusals without advancing the flush's verification cursor.</summary>
    public virtual bool RefusesOwnership() => false;

    /// <summary>Verifies ownership through the given entry count, advancing only the flush's cursor.</summary>
    public virtual void VerifyOwnershipThrough(int count) { }

    /// <summary>
    /// Visits loaded entities for pure collection inspection, handing each
    /// the visitor's value for it, with which it visits its collection fields (ADR-0009, Decision 5).
    /// </summary>
    /// <param name="visitor">The visitor the entities hand their collections to.</param>
    public virtual void CascadeCollections(ICollectionVisitor visitor) { }

    /// <summary>
    /// Visits the loaded entities for the dirty check, which also learns, owner by owner, whether a
    /// membership change would write the owner's version (ADR-0024); shaped like the write pass's overload.
    /// </summary>
    /// <param name="inspection">The inspection the entities hand their collections to.</param>
    public virtual void CascadeCollections(ICollectionInspection inspection) { }

    /// <summary>Runs the sealed write pass, separately from the inspection visitor's callbacks.</summary>
    /// <exception cref="InvalidOperationException">The identifier of a removed entity was altered.</exception>
    public virtual void CascadeCollections(CollectionCascadePass pass) { }

    /// <summary>Makes the guard of a loaded, versioned owner due, because the cascade pass found its collection changed (ADR-0024).</summary>
    /// <param name="owner">The owner the pass visited.</param>
    /// <returns><see langword="true"/> if this tracker tracks the owner as a loaded entity with a version.</returns>
    public virtual bool MarkVersionDue(object owner) => false;

    /// <summary>Re-captures the snapshot of every entry the flush wrote.</summary>
    public abstract void AcceptWrites();

    /// <summary>
    /// Gets whether a flush holds entries of this type in a writing state: from the moment it marks
    /// one until it accepts or rejects them, which for an automatic flush before a native statement
    /// is the end of that statement's implicit transaction (ADR-0031, Decision 5).
    /// </summary>
    public virtual bool IsWriting => false;

    /// <summary>
    /// Forgets every entry and keeps the table's capacity (ADR-0031, Decision 4): pending writes are
    /// discarded and the bags of this session that the entities hold are detached.
    /// </summary>
    /// <param name="eviction">Detaches the bags; it cascades to no member, for every tracker clears.</param>
    public virtual void Clear(EntityEviction eviction) { }

    /// <summary>
    /// Compacts the entry table when enough of its slots are forgotten, remapping every index kept
    /// beside it (ADR-0031, Decision 6). Called only where no index is held: outside a flush and
    /// outside a statement.
    /// </summary>
    public virtual void CompactIfSparse() { }

    /// <summary>Returns every entry the failed flush wrote to the state it had before.</summary>
    public abstract void RejectWrites();
}

/// <summary>The per-session state of one entity type, as <c>Add</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal abstract class EntityTracker<TEntity>
    : EntityTracker,
        IEntityStaging,
        ICascadeMembers<TEntity>,
        IOwnerLinks<TEntity>
    where TEntity : class
{
    protected EntityTracker(int flushRank)
        : base(flushRank) { }

    /// <summary>Gets whether collection members require tenant ownership verification.</summary>
    public abstract bool RequiresMembershipVerification { get; }

    /// <summary>Gets the session's loaders of this entity type's associations.</summary>
    public abstract AssociationLoaders Loaders { get; }

    /// <summary>Tracks an entity for insert. Adding the instance already tracked does nothing.</summary>
    /// <param name="entity">The entity.</param>
    /// <exception cref="InvalidOperationException">Another instance with the same identifier is tracked.</exception>
    public abstract void Add(TEntity entity);

    /// <summary>Binds this session's mandatory ownership parameter, if mapped.</summary>
    public abstract void BindTenant(ParameterSink sink);

    /// <summary>
    /// Finds the entry of an instance as a lock sees it (ADR-0020, Decision 4): by its identifier,
    /// or, when the identifier was altered in memory, by reference, so the entry is the one the
    /// instance is tracked under.
    /// </summary>
    /// <remarks>
    /// It answers differently from <see cref="StandingOf"/> on purpose: a collection cascade asks
    /// <see cref="StandingOf"/> whether an instance may be admitted, and an instance whose identifier
    /// was altered must stay untracked there, so that <c>Add</c> reports the conflict; a lock asks
    /// where the instance's row is, and that is the entry the instance is tracked under, whatever its
    /// identifier says now. The next flush still refuses the altered identifier.
    /// </remarks>
    /// <param name="entity">The instance.</param>
    /// <param name="index">The entry; meaningful unless the instance is <see cref="EntityStanding.Untracked"/>.</param>
    /// <returns>How the instance stands in this session.</returns>
    public abstract EntityStanding EntryOf(TEntity entity, out int index);

    /// <summary>
    /// Writes into a command the statement that locks the row of a loaded entry and verifies it is
    /// still the row the session saw (ADR-0020, Decision 3). It binds exactly as a delete does: the
    /// tracked key, the entity's current version when it has one, then the tenant.
    /// </summary>
    /// <param name="index">The entry, as <see cref="EntryOf"/> found it.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareLock(
        int index,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>Creates the failure of a lock whose entry's row did not answer: gone, changed or no longer visible.</summary>
    /// <param name="index">The entry, as <see cref="EntryOf"/> found it.</param>
    /// <returns>The exception, naming the entity type and the key the entry is tracked under.</returns>
    public abstract StaleObjectStateException StaleAt(int index);

    /// <summary>Gets the identifier an entry is tracked under, boxed, for a message.</summary>
    /// <param name="index">The entry.</param>
    /// <returns>The tracked identifier.</returns>
    public abstract object IdentifierAt(int index);

    /// <summary>
    /// Writes into a command the statement of <see cref="LockMode.Force"/> (ADR-0020, Amendment 4):
    /// the version-only update of a loaded entry, the one an owner guard sends (ADR-0024,
    /// Decision 2), bound as it binds it, with the tenant appended.
    /// </summary>
    /// <param name="index">The entry, as <see cref="EntryOf"/> found it.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareIncrement(int index, DbCommand command, IParameterBinder binder);

    /// <summary>
    /// Refuses an entry whose instance was given another identifier in memory (ADR-0020, Amendment 4),
    /// as a flush refuses it: the statement of <see cref="LockMode.Force"/> binds the instance's
    /// current key, so it would increment another row.
    /// </summary>
    /// <param name="index">The entry, as <see cref="EntryOf"/> found it.</param>
    /// <exception cref="InvalidOperationException">The instance's identifier is not the one it is tracked under.</exception>
    public abstract void EnsureIdentifierUnaltered(int index);

    /// <summary>
    /// Takes what the statement of <see cref="LockMode.Force"/> reported and moves the entity to the
    /// version the row now holds, as an accepted flush does, and nothing else: the snapshot is
    /// untouched, so a column change still pending is still pending and its update checks the new
    /// version. It owns the stale rule of both kinds of version: a counter's update that affected no
    /// row, or a generated version's that returned none, throws and leaves the entity as it was.
    /// </summary>
    /// <param name="index">The entry, as <see cref="EntryOf"/> found it.</param>
    /// <param name="outcome">What the statement reported.</param>
    /// <exception cref="StaleObjectStateException">The statement found no row.</exception>
    /// <exception cref="InvalidOperationException">
    /// The provider did not report affected rows for a counter's update, or the statement of a
    /// generated version returned a result that is not a version (a contract violation).
    /// </exception>
    public abstract void AcceptIncrement(int index, IncrementOutcome outcome);

    /// <summary>
    /// Marks an entity for deletion (ADR-0007, Decision 2): a loaded one is deleted by the next
    /// flush; a new one is forgotten, so its insert never happens; one the session never saw is
    /// tracked as removed, so the flush deletes its row by identifier. Deleting a removed entity
    /// does nothing.
    /// </summary>
    /// <param name="entity">The entity.</param>
    /// <returns>
    /// <see langword="true"/> when the entity was new and is forgotten, so the members of its
    /// collections that the session tracks as new need their inserts cancelled (ADR-0009,
    /// Decision 5); <see langword="false"/> otherwise.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Another instance with the same identifier is tracked or is being read by a query, or a flush
    /// is writing the entity.
    /// </exception>
    public abstract bool Delete(TEntity entity);

    /// <summary>
    /// Cancels the inserts of the members of the collections of a new entity that <see cref="Delete"/>
    /// forgot: the flush never visits it, so its members would be inserted pointing at a parent that
    /// was never inserted.
    /// </summary>
    /// <param name="entity">The forgotten entity.</param>
    /// <param name="pass">The write pass that cancels the forgotten entity's children.</param>
    public abstract void CascadeForgotten(TEntity entity, CollectionCascadePass pass);

    /// <summary>
    /// Tells whether this instance is tracked, by reference, and not marked for deletion (ADR-0031,
    /// Decision 4); found by a scan when its identifier was altered in memory.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <returns><see langword="true"/> for a new or loaded entity tracked as this instance.</returns>
    public abstract bool Contains(TEntity entity);

    /// <summary>
    /// Stops tracking an instance and discards its pending write (ADR-0031, Decision 2), then hands
    /// its collections to <paramref name="eviction"/>, which detaches its bags and evicts the members
    /// of its <c>Cascade.All</c> collections. An instance this tracker does not hold is ignored.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <param name="eviction">The eviction in progress.</param>
    public abstract void Evict(TEntity entity, EntityEviction eviction);

    /// <summary>Tells where an instance stands with this tracker, for a collection cascade.</summary>
    /// <remarks>
    /// It finds the instance by its current identifier only, unlike <see cref="EntryOf"/>, which a
    /// lock uses and which finds it by reference when the identifier was altered: the cascade must
    /// not admit an instance under a key it is no longer tracked by.
    /// </remarks>
    /// <param name="entity">The instance.</param>
    /// <returns>
    /// <see cref="EntityStanding.Untracked"/> when this instance is not tracked, even if another
    /// instance holds its key (then <c>Add</c> reports the conflict); otherwise present or removed.
    /// </returns>
    public abstract EntityStanding StandingOf(TEntity entity);

    /// <summary>Verifies collection ownership without admitting or filling the member.</summary>
    public abstract void EnsureMembership(TEntity entity, string operation);

    /// <summary>Queries tenant membership without assigning ownership or tracking the entity.</summary>
    public abstract bool HasValidMembership(TEntity entity);

    /// <inheritdoc />
    public abstract object? OwnerOf(TEntity entity);

    /// <inheritdoc />
    public abstract object IdentifierOf(TEntity entity);

    /// <inheritdoc />
    public abstract bool WasDeletedUnseen(TEntity entity);

    /// <inheritdoc />
    public abstract bool TryLinkOwner(
        TEntity entity,
        object owner,
        ICollectionOwnerKey key,
        out object? linked
    );

    /// <summary>
    /// Turns a query row into an entity (ADR-0006, Decision 8). It reads the key once and probes the
    /// identity map: a tracked row returns the tracked instance and hydrates nothing, so its state is
    /// not overwritten; a miss hydrates the row and tracks it as loaded.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not generic, unlike the hydrate contract: the closed tracker calls <c>ReadId&lt;ColumnMap&gt;</c>
    /// and <c>Hydrate&lt;ColumnMap&gt;</c>, so a query costs one virtual call per row and no generic
    /// virtual dispatch. It does not reuse <c>Load</c>, which assumes the requested key was just
    /// missed; a query has probed nothing. It is declared here, without the identifier type,
    /// because <c>AddEntity&lt;TEntity&gt;()</c> names only the entity and reaches the tracker
    /// through the session's untyped lookup.
    /// </para>
    /// <para>
    /// It never stages: a call inside an explicit transaction joins its rows to the identity map as
    /// read. The call that opened a staging set reads through <see cref="MaterializeStaged{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/>
    /// instead, so the choice is the reading call's, never inferred from a set some other call
    /// opened (ADR-0006, Decision 9).
    /// </para>
    /// <para>
    /// A tracked entity is returned in any state (new, loaded, removed, or being written by a
    /// flush). Unlike <c>Get</c>, a query returns a removed entity too, because a result list cannot
    /// hold a <see langword="null"/>; the other flush modes flush before a query, so its row is gone
    /// (ADR-0007, Decision 2).
    /// </para>
    /// <para>
    /// A query that refreshes the entities it finds tracked (ADR-0023, Amendment 2) passes
    /// <paramref name="refresh"/>: a tracked entity that is loaded or marked for deletion takes the
    /// row as it says; one that is new, or being inserted, updated or deleted by a flush, is returned
    /// as it is. A miss is tracked in the mode's tracking, and a read-only loaded hit is promoted
    /// when the mode promotes (ADR-0032, Decisions 3 and 5).
    /// </para>
    /// </remarks>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="columns">Where each shape column is in the result, resolved for its header.</param>
    /// <param name="refresh">What a tracked row does to its entity.</param>
    /// <param name="mode">How the call tracks what it reads.</param>
    /// <param name="added">
    /// <see langword="true"/> when the row created a new entity, whether it was tracked or
    /// staged; <see langword="false"/> when it returned an entity already tracked or staged. A
    /// stream needs it (Decision 9: a driver failure after a new entity discards the session), at
    /// no extra call.
    /// </param>
    /// <returns>The tracked entity.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity Materialize<TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// <see cref="Materialize{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/> for a row read with a lock (ADR-0020, Decision 5): a tracked row
    /// returns the tracked instance, in any state and never overwritten, and tells when the instance
    /// is loaded with another version than the row's; a miss hydrates the row and tracks it in the
    /// mode's tracking (ADR-0032, Decision 3). A read-only loaded hit whose row agrees is promoted
    /// when the mode promotes; a stale one is left as it is. It never stages: a lock is read inside
    /// the user's transaction.
    /// </summary>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="columns">Where each shape column is in the result.</param>
    /// <param name="mode">How the call tracks what it reads.</param>
    /// <param name="stale">
    /// The entry whose entity is loaded with another version than the row holds, for
    /// <see cref="StaleAt"/>; <see langword="null"/> when the row agrees with the session.
    /// </param>
    /// <returns>The tracked entity.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity MaterializeLocked<TColumns>(
        DbDataReader reader,
        TColumns columns,
        ReadMode mode,
        out int? stale
    )
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// <see cref="Materialize{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/> for the call that opened the staging set (ADR-0006, Decision 9):
    /// a tracked row returns the tracked instance; otherwise the set is probed, so a duplicate row
    /// gives the staged instance; a new row is hydrated, the identity map is probed again, because
    /// a converter may have added the row's key while it hydrated, and only then is it staged.
    /// </summary>
    /// <remarks>
    /// It refreshes the entities it finds tracked and reads in a mode as
    /// <see cref="Materialize{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/> does. A staged row keeps the mode's tracking until the set is
    /// published; a promotion happens at the hit and is not undone if the call fails (ADR-0032,
    /// Decision 5).
    /// </remarks>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="columns">Where each shape column is in the result, resolved for its header.</param>
    /// <param name="refresh">What a tracked row does to its entity.</param>
    /// <param name="mode">How the call tracks what it reads.</param>
    /// <param name="added">
    /// <see langword="true"/> when the row staged a new entity; <see langword="false"/> when it
    /// returned an entity already tracked or staged.
    /// </param>
    /// <returns>The tracked or staged entity.</returns>
    /// <exception cref="InvalidOperationException">
    /// No staging set is open, the row's key reads as null, or a converter added the row's key
    /// while it hydrated.
    /// </exception>
    public abstract TEntity MaterializeStaged<TColumns>(
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode,
        out bool added
    )
        where TColumns : struct, IColumnMap;

    /// <summary>
    /// Opens the staging set of one query call (ADR-0006, Decision 9): until it is published or
    /// dropped, the opening call's <see cref="MaterializeStaged{TColumns}(DbDataReader, TColumns, EntityRefresh, ReadMode, out bool)"/> stages the new entities instead
    /// of tracking them, and <see cref="Add"/> of a staged key throws.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A set is already open: a query of this entity type is still reading its rows. The open set
    /// is left as it is.
    /// </exception>
    public abstract void OpenStaging();

    /// <summary>Drops the open staging set, if any: its entities are never tracked.</summary>
    public abstract void DropStaged();

    /// <summary>
    /// Tracks every staged entity as loaded, all or nothing: it checks every staged key against the
    /// identity map before it adds any. The set is closed whatever happens.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// No set is open, or a staged key is tracked already; then nothing is published.
    /// </exception>
    public abstract void PublishStaged();

    /// <inheritdoc cref="IEntityStaging.ThrowIfUnpublishable"/>
    public abstract void ThrowIfUnpublishable();

    /// <inheritdoc cref="IEntityStaging.PublishValidated"/>
    public abstract void PublishValidated();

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
    /// Verifies the tenant of an entry a call will promote once its statement succeeded, before
    /// that statement is sent (ADR-0032, Decision 5, step 1): <c>Get(id, LockMode.Force)</c>
    /// promotes only after its increment, but must not write for an instance it cannot promote.
    /// </summary>
    /// <param name="index">The entry.</param>
    /// <exception cref="TenantMismatchException">The instance belongs to another tenant; it stays read-only.</exception>
    public abstract void EnsurePromotable(int index);

    /// <summary>
    /// Makes a read-only loaded entry writable, refreshing nothing (ADR-0032, Decision 5): a locked
    /// <c>Get</c> calls it once its lock has verified the row, so a stale row promotes nothing.
    /// </summary>
    /// <param name="index">The entry, which <see cref="Promotes"/> answered for.</param>
    /// <exception cref="TenantMismatchException">The instance belongs to another tenant; it stays read-only.</exception>
    public abstract void Promote(int index);
}

/// <summary>The per-session state of one entity type, as <c>Get</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TId">The identifier type.</typeparam>
internal abstract class EntityTracker<TEntity, TId> : EntityTracker<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
{
    protected EntityTracker(int flushRank)
        : base(flushRank) { }

    /// <summary>Looks an identifier up in the identity map, as <c>Get</c> does.</summary>
    /// <remarks>
    /// A read-only loaded hit is promoted when the call's mode promotes; one marked for deletion
    /// answers <see langword="null"/> and promotes nothing (ADR-0032, Decision 5).
    /// </remarks>
    /// <param name="id">The identifier.</param>
    /// <param name="mode">How the call tracks what it reads.</param>
    /// <param name="entity">
    /// The tracked entity; <see langword="null"/> when the identifier is not tracked, or its entity
    /// is marked for deletion.
    /// </param>
    /// <returns>
    /// <see langword="true"/> if the identifier is tracked, even as removed: then <c>Get</c> answers
    /// <see langword="null"/> without asking the database.
    /// </returns>
    /// <exception cref="TenantMismatchException">A promoted instance belongs to another tenant; it stays read-only.</exception>
    public abstract bool TryFind(TId id, ReadMode mode, out TEntity? entity);

    /// <summary>
    /// Looks an identifier up in the identity map and promotes nothing: a locked <c>Get</c> finds
    /// its instance before the lock and promotes it once the lock has verified the row (ADR-0032,
    /// Decision 5).
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">
    /// The tracked entity; <see langword="null"/> when the identifier is not tracked, or its entity
    /// is marked for deletion.
    /// </param>
    /// <returns><see langword="true"/> if the identifier is tracked, even as removed.</returns>
    public abstract bool TryFind(TId id, out TEntity? entity);

    /// <summary>
    /// Finds an entity a statement of the call in progress staged and that is not tracked yet
    /// (ADR-0022, Decision 4): a second reference to the same target type in one call asks only for
    /// the keys the first did not answer.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="entity">The staged entity, when found.</param>
    /// <returns><see langword="true"/> when the open staging holds the identifier.</returns>
    public abstract bool TryFindStaged(TId id, [MaybeNullWhen(false)] out TEntity entity);

    /// <summary>Reads the identifier of an entity as its type, without boxing it.</summary>
    /// <param name="entity">The entity.</param>
    /// <returns>Its mapped identifier.</returns>
    public abstract TId IdOf(TEntity entity);

    /// <summary>Writes the statement and key parameters that load one row into a command.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder);

    /// <summary>
    /// Writes the statement that loads the rows of several keys, the keys as one array parameter and
    /// the tenant after it (ADR-0022, Decision 4), into a command.
    /// </summary>
    /// <param name="keys">The distinct keys, in the order their rows are asked for.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>Writes the statement and key parameters that load one row and lock it (ADR-0020) into a command.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="rowLock">The lock to take.</param>
    /// <param name="command">A new command with no parameters.</param>
    /// <param name="binder">The binder of the command's driver.</param>
    public abstract void PrepareSelectByIdLocked(
        TId id,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    );

    /// <summary>
    /// Turns the row read for <paramref name="requestedId"/>, which missed the identity map, into a
    /// tracked entity. The key is read once. When it differs from <paramref name="requestedId"/>
    /// (a non-binary collation matched <c>"ABC"</c> to the row <c>"abc"</c>), the row's own
    /// identifier may be tracked: the tracked instance wins and nothing is hydrated, so the identity
    /// map never holds two instances of one row.
    /// </summary>
    /// <remarks>
    /// It assumes the caller has just probed <paramref name="requestedId"/> and missed it, as
    /// <c>Get</c> does, so a row whose key equals it is never probed again. It is the get-by-id path
    /// only: a query, which has probed nothing, must not reuse it. The map compares keys with
    /// <see cref="EqualityComparer{T}.Default"/>, not with the database's collation, so an entity
    /// added as <c>"ABC"</c> and a row loaded as <c>"abc"</c> remain two instances.
    /// </remarks>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="requestedId">The identifier the row was selected by, already missed.</param>
    /// <param name="mode">How the call tracks what it reads (ADR-0032, Decision 3).</param>
    /// <returns>
    /// The tracked entity; <see langword="null"/> when the row's own identifier is tracked and
    /// marked for deletion, because <c>Get</c> never returns a removed entity.
    /// </returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    public abstract TEntity? Load(DbDataReader reader, TId requestedId, ReadMode mode);

    /// <summary>
    /// <see cref="Load(DbDataReader, TId, ReadMode)"/> for a row read with a lock (ADR-0020, Decision 3). When the row's own
    /// identifier is tracked as loaded, the row is locked already and is never hydrated again, so
    /// its version is compared with the tracked entity's.
    /// </summary>
    /// <param name="reader">The reader positioned on the row.</param>
    /// <param name="requestedId">The identifier the row was selected by, already missed.</param>
    /// <param name="mode">How the call tracks what it reads (ADR-0032, Decision 3).</param>
    /// <returns>The tracked entity; <see langword="null"/> when the row's own identifier is marked for deletion.</returns>
    /// <exception cref="InvalidOperationException">The row's key reads as null.</exception>
    /// <exception cref="StaleObjectStateException">The row's own identifier is tracked as loaded with another version.</exception>
    public abstract TEntity? LoadLocked(DbDataReader reader, TId requestedId, ReadMode mode);
}

/// <summary>
/// The tracker closed over the generated persistence: every call through
/// <typeparamref name="TPersistence"/> is static, so its loops are monomorphic.
/// </summary>
internal sealed class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : EntityTracker<TEntity, TId>,
        ICollectionOwners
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

        if (TPersistence.Shape.IsTenantScoped != ownership.HasTenantPredicate)
        {
            throw new InvalidOperationException(
                "A tenant-scoped shape requires an ownership tracker."
            );
        }
    }

    public override bool HasCollections => _hasCollections;

    public override bool IsOwnedChild => _statements.OwnerKey is not null;

    /// <summary>Gets how many times a pass walked the entries to reset or verify owner links.</summary>
    internal int OwnerLinkWalks => _ownerLinkWalks;

    public override bool RequiresMembershipVerification => _ownership.HasTenantPredicate;

    public override AssociationLoaders Loaders => _loaders;

    public override void BindTenant(ParameterSink sink) => _ownership.Bind(sink);

    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        if (!write.Kind.ChecksRows())
        {
            return;
        }

        if (affected < 0)
        {
            throw new InvalidOperationException(
                $"The database provider did not report the rows affected by the write of {typeof(TEntity)}, so the write cannot be checked. A provider must report the affected rows of every update and delete (DatabaseProvider)."
            );
        }

        if (affected == 0)
        {
            throw TorporTelemetry.Raised(StaleAt(write.Index), typeof(TEntity));
        }
    }

    public override int TrackedCount => _entries.TrackedCount;

    public override int EntrySlots => _entries.Count;

    public override int SnapshotCapacity => _entries.SnapshotCapacity;

    public override bool HasGeneratedVersion => _isVersionGenerated;

    public override bool IsVersioned => _isVersioned;

    public override bool ReturnsVersion(WriteKind kind) =>
        _isVersionGenerated && kind != WriteKind.Delete;

    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    )
    {
        if (!returned)
        {
            throw new InvalidOperationException(
                $"The write of {typeof(TEntity)} returned no generated version (affected rows: {affected}), so its entity cannot learn the new version. The database or the dialect must return it: a dialect must render the RETURNING list of the statement (ADR-0016)."
            );
        }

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

    public override void PrepareSelectById(TId id, DbCommand command, IParameterBinder binder)
    {
        command.CommandText = _statements.SelectById;
        var sink = new ParameterSink(command.Parameters, binder);

        TPersistence.BindId(id, sink);
        _ownership.Bind(sink);
    }

    public override void PrepareSelectByKeys(
        IReadOnlyList<TId> keys,
        DbCommand command,
        IParameterBinder binder
    )
    {
        // One value per key column: SelectByKeys reads a composite key through one array per leaf.
        var collector = new KeyCollector(binder, TPersistence.Shape.KeyOrdinals.Length);

        foreach (var key in keys)
        {
            TPersistence.BindId(key, collector.Sink());
            collector.EndKey();
        }

        command.CommandText = _statements.SelectByKeys;
        collector.BindArray(command.Parameters);
        _ownership.Bind(new ParameterSink(command.Parameters, binder));
    }

    public override void PrepareSelectByIdLocked(
        TId id,
        SqlRowLock rowLock,
        DbCommand command,
        IParameterBinder binder
    )
    {
        command.CommandText = _statements.SelectByIdLocked(rowLock);
        var sink = new ParameterSink(command.Parameters, binder);

        TPersistence.BindId(id, sink);
        _ownership.Bind(sink);
    }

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
        new(typeof(TEntity), _entries.IdAt(index));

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
        _ownership.VerifyRow(reader, columns);
        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();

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
        _ownership.VerifyRow(reader, columns);
        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();

        if (!_entries.TryFindIndex(id, out var index))
        {
            stale = null;

            return TrackLoaded(reader, columns, id, mode.Tracking);
        }

        // A stale row fails the call once its rows are read, so it promotes nothing, as LoadLocked
        // refuses a stale row before it promotes.
        if (IsStaleRow(index, reader, columns))
        {
            stale = index;

            return _entries.EntityAt(index);
        }

        stale = null;
        Hit(index, reader, columns, EntityRefresh.None, mode);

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

        _ownership.VerifyRow(reader, columns);
        var id = TPersistence.ReadId(reader, columns) ?? throw NullKey();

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

            if (staged.Tracking == EntityTracking.ReadOnly || !IsMutable)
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

    public override bool IsReadOnly(TEntity entity) => _entries.IsReadOnly(IndexOfTracked(entity));

    public override void SetReadOnly(TEntity entity, bool readOnly)
    {
        var index = IndexOfTracked(entity);
        var state = _entries.StateAt(index);

        // A loaded owner whose guard the flush is writing (ADR-0024) is being written too.
        if (
            state is EntryState.Inserting or EntryState.Updating or EntryState.Deleting
            || _guards.IsWriting(index)
        )
        {
            throw BeingWritten(_entries.IdAt(index), "change the read-only mode of");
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

    public override void EnsurePromotable(int index) =>
        _ownership.Ensure(
            _entries.EntityAt(index),
            TenantAssignment.Verify,
            TenantOperations.Promote
        );

    /// <summary>Finds the entry of a tracked instance, by its identifier or by reference, or refuses an instance this tracker does not hold.</summary>
    private int IndexOfTracked(TEntity entity) =>
        TryFindTracked(entity, out var index) || _entries.TryFindInstance(entity, out index)
            ? index
            : throw HasNoMode(TPersistence.IdOf(entity));

    public override bool ReadOnlyAt(int index) =>
        _entries.ReadOnlyCount != 0 && _entries.IsReadOnly(index);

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
            if (_entries.StateAt(index) is EntryState.New && _links.OwnerOf(index) is null)
            {
                throw UnownedChild(index, edge);
            }
        }
    }

    private InvalidOperationException UnownedChild(int index, OwnerKeyEdge edge) =>
        new(
            $"'{typeof(TEntity).Name}' with identifier '{_entries.IdAt(index)}' is a child of the collection {edge.Owner}.{edge.Collection}, which owns its NOT NULL key {edge.Columns}, but it is in no {edge.Owner}'s collection: add it to its owner's collection."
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
        _ownership.VerifyRow(reader, columns);
        id = TPersistence.ReadId(reader, columns) ?? throw NullKey();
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
            TPersistence.RefreshVersion(entity, reader, columns);

            return;
        }

        TPersistence.Refresh(entity, reader, columns);

        // A read-only entry takes the members and keeps no snapshot (ADR-0032, Decision 5).
        if (!ReadOnlyAt(index))
        {
            _entries.ReplaceSnapshot(index, TPersistence.Capture(entity));
        }
    }

    /// <summary>
    /// A row of a call that found its entry tracked: the entry is refreshed as the call says, and
    /// promoted around that refresh when the call's mode promotes it (ADR-0032, Decision 5).
    /// </summary>
    private void Hit<TColumns>(
        int index,
        DbDataReader reader,
        TColumns columns,
        EntityRefresh refresh,
        ReadMode mode
    )
        where TColumns : struct, IColumnMap
    {
        if (Promotes(index, mode))
        {
            Promote(index, reader, columns, refresh);

            return;
        }

        RefreshTracked(index, reader, columns, refresh);
    }

    public override bool Promotes(int index, ReadMode mode) =>
        mode.Promotes
        && ReadOnlyAt(index)
        && IsMutable
        && _entries.StateAt(index) == EntryState.Loaded;

    /// <summary>A promotion that refreshes nothing: <c>Get</c>'s hit, a locked <c>Get</c> once its lock verified the row, and <c>SetReadOnly(entity, false)</c>.</summary>
    public override void Promote(int index) =>
        Promote(index, reader: null, default(OrderedColumns), EntityRefresh.None);

    /// <summary>
    /// Makes a read-only loaded entry writable, in ADR-0032 Decision 5's order, so the snapshot
    /// describes the instance as the call returns it: the tenant the ownership scan skipped while
    /// the entry was read-only is verified (a refusal fails the call and leaves it read-only); the
    /// row's refresh is applied; the snapshot is captured and the flag cleared; and the owner's
    /// collections take their current membership as their baseline, so a change made to them while
    /// it was read-only is not written either (Decision 5).
    /// </summary>
    private void Promote<TColumns>(
        int index,
        DbDataReader? reader,
        TColumns columns,
        EntityRefresh refresh
    )
        where TColumns : struct, IColumnMap
    {
        var entity = _entries.EntityAt(index);

        EnsurePromotable(index);

        if (reader is not null)
        {
            RefreshTracked(index, reader, columns, refresh);
        }

        _entries.MarkWritable(index, TPersistence.Capture(entity));

        if (_hasCollections)
        {
            TPersistence.CascadeCollections(entity, CollectionBaseline.Enter(entity, _loaders));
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

        if (tracking == EntityTracking.ReadOnly || !IsMutable)
        {
            _entries.AddReadOnly(id, entity);
        }
        else
        {
            _entries.AddLoaded(id, entity, TPersistence.Capture(entity));
        }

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
        && !TPersistence.MatchesRowVersion(_entries.EntityAt(index), reader, columns);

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

            var mode = state switch
            {
                EntryState.Removed => CascadeMode.Removed,
                EntryState.New => CascadeMode.Added,
                _ => LoadedMode(index),
            };

            VerifyOwnershipThrough(index + 1);
            TPersistence.CascadeCollections(entity, pass.Enter(entity, mode, _loaders));
        }
    }

    /// <summary>How the cascade visits a loaded owner: a read-only one only has its collections checked (ADR-0032, Decision 4).</summary>
    private CascadeMode LoadedMode(int index) =>
        ReadOnlyAt(index) ? CascadeMode.ReadOnly : CascadeMode.Loaded;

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
        _ownership.Ensure(entity, TenantAssignment.Verify, TenantOperations.WriteBinding);
        var sink = new ParameterSink(parameters, binder);

        switch (write.Kind)
        {
            case WriteKind.Insert:
                BindInsert(write.Index, entity, parameters, binder);

                return _statements.Insert;
            case WriteKind.VersionOnly:
                TPersistence.BindUpdate(entity, default, VersionWrite.Checked, sink);
                _ownership.Bind(sink);

                return _statements.Update(default, VersionWrite.Checked);
            case WriteKind.Update:
            {
                var version = _guards.VersionWriteOf(write.Index);

                TPersistence.BindUpdate(entity, write.Changes, version, sink);
                _ownership.Bind(sink);

                return _statements.Update(write.Changes, version);
            }
            case WriteKind.Delete:
                // The tracked id, not the entity's: NextWrite already guaranteed they are equal,
                // and Forget clears the entity, which is why the table stores the id.
                TPersistence.BindId(_entries.IdAt(write.Index), sink);
                TPersistence.BindVersion(entity, sink);
                _ownership.Bind(sink);

                return _statements.Delete;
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
    private void BindInsert(
        int index,
        TEntity entity,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        if (_statements.OwnerKey is not { } edge)
        {
            TPersistence.BindInsert(entity, new ParameterSink(parameters, binder));

            return;
        }

        if (edge.SharedOrdinals is null)
        {
            var sink = new ParameterSink(parameters, binder);

            TPersistence.BindInsert(entity, sink);
            BindOwnerKey(index, edge, sink);

            return;
        }

        // One per insert, so only a composite owner key that shares a column pays for it.
        var check = new SharedOwnerKeyCheck(edge).Start(binder);
        var checkedSink = new ParameterSink(parameters, check);

        TPersistence.BindInsert(entity, checkedSink);
        check.BeginOwnerKey();
        BindOwnerKey(index, edge, checkedSink);

        if (!check.Matches)
        {
            throw check.Refusal(
                $"'{typeof(TEntity).Name}' with identifier '{_entries.IdAt(index)}'"
            );
        }
    }

    /// <summary>Appends the owner's key to the insert of a key-owning collection's child (ADR-0019), after every mapped column.</summary>
    private void BindOwnerKey(int index, OwnerKeyEdge edge, ParameterSink sink)
    {
        if (!_links.TryBind(index, sink))
        {
            throw UnownedChild(index, edge);
        }
    }

    public override void AcceptWrites()
    {
        RequireReturnedVersions();

        for (var index = 0; _pendingWrites > 0 && index < _entries.Count; index++)
        {
            switch (_entries.StateAt(index))
            {
                case EntryState.Inserting:
                    AcceptReturnedVersion(index);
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
                    _entries.Forget(index);
                    _links.Clear(index);
                    _pendingWrites--;

                    break;
            }
        }
    }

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
        var entity = TPersistence.Hydrate(reader, columns, id);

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
            _ => true,
        };

    /// <summary>
    /// Decides whether an entry needs a write of a kind, without marking it: the one decision behind
    /// both <see cref="NextWrite"/> and the lookahead of <see cref="HasWrite"/>, so they cannot
    /// diverge.
    /// </summary>
    private bool NeedsWrite(WriteKind kind, int index, out PendingWrite write)
    {
        var state = _entries.StateAt(index);

        switch (kind)
        {
            case WriteKind.Insert when state == EntryState.New:
                write = new PendingWrite(this, index, WriteKind.Insert, default);

                return true;
            case WriteKind.Update when state == EntryState.Loaded && !ReadOnlyAt(index):
                var changes = TPersistence.Changes(
                    _entries.EntityAt(index),
                    in _entries.SnapshotAt(index)
                );

                write = new PendingWrite(this, index, WriteKind.Update, changes);

                return !changes.IsEmpty;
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
        _entries.MarkNew(index);
        TPersistence.AttachLoaders(_entries.EntityAt(index), _loaders, EntityOrigin.Added);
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

        if (tracking == EntityTracking.ReadOnly || !IsMutable)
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

    private static InvalidOperationException AlreadyTracked(TId id) =>
        new(
            $"Another instance of '{typeof(TEntity).FullName}' with identifier '{id}' is already tracked by this session."
        );

    /// <summary>
    /// A persistence that is not generated, or a converter that breaks its contract, can return a
    /// null key; the identity map cannot hold one.
    /// </summary>
    private static InvalidOperationException NullKey() =>
        new(
            $"The key of a '{typeof(TEntity).FullName}' row was read as null by '{typeof(TPersistence).FullName}'."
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
