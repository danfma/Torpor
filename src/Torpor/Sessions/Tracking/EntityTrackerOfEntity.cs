using System;
using System.Data.Common;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Tracking;

/// <summary>The per-session state of one entity type, as <c>Add</c> sees it.</summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
internal abstract partial class EntityTracker<TEntity>
    : EntityTracker,
        IEntityStaging,
        ICascadeMembers<TEntity>,
        IOwnerLinks<TEntity>,
        ITenantBinder,
        ICollectionScopeBinder
    where TEntity : class
{
    protected EntityTracker(int flushRank)
        : base(flushRank) { }

    /// <summary>Gets the staging target deduplicated by <see cref="CallStaging"/> (returns the root tracker for subtypes).</summary>
    public virtual IEntityStaging StagingTarget => this;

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

    /// <summary>Binds the parameters after the key in a collection select of this type.</summary>
    public virtual void BindScope(ParameterSink sink) => BindTenant(sink);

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

    /// <summary>Creates the join rows of an edge that targets this entity, closed over its identifier (ADR-0035).</summary>
    public abstract OwningJoin<TEntity> CreateJoin();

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
}
