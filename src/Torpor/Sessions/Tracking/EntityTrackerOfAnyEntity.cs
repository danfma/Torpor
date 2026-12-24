using System;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The per-session state of one entity type, as the flush sees it: a CPU-only core that finds the
/// pending writes and prepares their commands, so the sync and async flushes differ only in how
/// they execute them.
/// </summary>
/// <remarks>
/// A flush calls <see cref="NextWrite"/> and <see cref="WriteSource.PrepareWrite"/> for each pending write,
/// kind by kind (inserts, updates, deletes), executes it (alone, or in one batch with the others),
/// and then calls <see cref="AcceptWrites()"/> once every write succeeded, or
/// <see cref="RejectWrites"/> if one failed, so the same changes are written by the next flush.
/// After the first write, it calls <see cref="HasWrite"/> to learn, before executing anything,
/// whether that write is the only one.
/// </remarks>
internal abstract class EntityTracker : WriteSource, ICollectionOwnership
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

    /// <inheritdoc />
    /// <remarks>A tracker that does not check rows (a test double) checks nothing.</remarks>
    public override void VerifyAffected(in PendingWrite write, int affected) { }

    /// <inheritdoc />
    /// <remarks>A tracker that does not read versions (a test double) returns none.</remarks>
    public override bool ReturnsVersion(WriteKind kind) => false;

    /// <inheritdoc />
    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    ) { }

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

    /// <summary>Gets the entities this tracker tracks now (forgotten ones excluded), for the flush instrument (ADR-0028).</summary>
    public virtual int TrackedCount => 0;

    /// <summary>Gets what the entry table holds; read by tests only, through <see cref="TrackerFootprint"/>.</summary>
    public virtual TrackerFootprint Footprint => default;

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
    /// Gets whether the entity type owns collections, so a flush's cascade pass visits its entities
    /// (ADR-0009, Decision 5). A type without collections is never visited and pays nothing.
    /// </summary>
    public virtual bool HasCollections => false;

    /// <summary>
    /// Gets the write kinds this tracker can ever produce, fixed when it is created: the flush walks
    /// a kind only when a placed tracker has it. A tracker that writes more than its entity's rows
    /// says so here. Every tracker declares it: a default would hide a forgotten declaration, and
    /// the writes of a kind no tracker declares are never sent.
    /// </summary>
    public abstract WriteKindSet PossibleWrites { get; }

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

    /// <summary>Re-captures the snapshot of every entry the flush wrote, removing deleted entities from live unloaded queues.</summary>
    public virtual void AcceptWrites(IQueuedRowRegistry? queuedRows) => AcceptWrites();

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

    /// <summary>Clears staged element collection writes before a cascade round (ADR-0036).</summary>
    public virtual void ResetElementWrites() { }

    /// <summary>Settles touched element collection bags after a successful flush (ADR-0036).</summary>
    public virtual void AcceptElementWrites() { }

    /// <summary>Clears staged element collection writes after a failed flush or clear (ADR-0036).</summary>
    public virtual void RejectElementWrites() { }
}
