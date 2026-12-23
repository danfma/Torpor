using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Joins;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Loads the members of one collection edge for its owners (ADR-0009, Decision 3): the session's one
/// loader for that edge, shared by every owner of the entity type. Generated persistence hands it to a
/// <see cref="PersistentBag{T}"/>; only the session implements it.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class CollectionLoader<TChild>
    where TChild : class
{
    internal CollectionLoader(
        Type ownerType,
        string collection,
        Cascade cascade,
        bool optimisticLock,
        bool readOnly = false
    )
    {
        OwnerType = ownerType;
        Collection = collection;
        Cascade = cascade;
        OptimisticLock = optimisticLock;
        IsReadOnly = readOnly;
    }

    /// <summary>Gets the type of the entity that owns the collection.</summary>
    internal Type OwnerType { get; }

    /// <summary>Gets the name of the collection field, for messages.</summary>
    internal string Collection { get; }

    /// <summary>Gets what the collection cascades at the flush.</summary>
    internal Cascade Cascade { get; }

    /// <summary>Gets whether bags using this loader refuse mutating members.</summary>
    internal bool IsReadOnly { get; }

    /// <summary>Gets whether a change of the collection's membership increments and checks its owner's version (ADR-0024).</summary>
    internal bool OptimisticLock { get; }

    /// <summary>Gets whether the owner's composite key has any database-typed leaf (such as a native enum).</summary>
    internal virtual bool AllowDatabaseTypes => false;

    /// <summary>
    /// Gets how the owner's key is bound when the collection owns it (ADR-0019, <c>.Key</c>), or
    /// <see langword="null"/> for an inverse collection, whose children write the key themselves.
    /// </summary>
    internal virtual ICollectionOwnerKey? OwnedKey => null;

    /// <summary>
    /// Gets what binds the select's parameters after the owner's key, when that is not the child
    /// entity's own tenant: the owner's tenant, for a many-to-many collection.
    /// </summary>
    internal virtual ICollectionScopeBinder? Scope => null;

    /// <summary>
    /// Links the children a load returned to the owner, when the collection owns the key, so their
    /// inserts and the cascade know whose they are. Does nothing for an inverse collection.
    /// </summary>
    /// <param name="members">The loaded children.</param>
    /// <param name="owner">The entity that owns the collection.</param>
    internal virtual void LinkLoaded(IList<TChild> members, object owner) { }

    /// <summary>
    /// Gets the join rows the collection's bags write, for the owning side of a many-to-many
    /// (ADR-0035); <see langword="null"/> for any other collection.
    /// </summary>
    internal virtual OwningJoin<TChild>? Join => null;

    /// <summary>Tells whether a many-to-many field of the owner still holds the bag.</summary>
    internal virtual bool OwnerHolds(object owner, IList<TChild> bag) => false;

    /// <summary>Gets <see cref="Join"/> if anything has needed it yet, without creating it.</summary>
    internal virtual OwningJoin<TChild>? CreatedJoin => null;

    /// <summary>Gets whether the collection's bags write join rows; creates nothing.</summary>
    internal virtual bool WritesJoin => false;

    /// <summary>Gets whether a loaded collection keeps a snapshot of its members, to find orphans.</summary>
    // Read-only bags refuse mutations, so they never produce orphans to diff against a snapshot.
    internal bool KeepsSnapshot => !IsReadOnly && (Cascade & Cascade.DeleteOrphans) != 0;

    /// <summary>Tells whether the loader reads through a session: a collection belongs to one only.</summary>
    /// <param name="session">The session.</param>
    /// <returns><see langword="true"/> for the session that created the loader.</returns>
    internal abstract bool IsLoadedBy(object session);

    /// <summary>
    /// Throws <see cref="NotSupportedException"/> whenever <see cref="IsReadOnly"/> is
    /// <see langword="true"/>; does nothing for writable collections.
    /// </summary>
    /// <param name="owner">The entity that owns the collection.</param>
    internal void ThrowIfReadOnly(object owner)
    {
        if (IsReadOnly)
        {
            throw new NotSupportedException(ReadOnlyMessage(owner));
        }
    }

    /// <summary>Creates the message when a read-only bag built on this loader refuses a mutation.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    private protected virtual string ReadOnlyMessage(object owner) =>
        $"Cannot modify the {typeof(TChild).Name} collection '{Collection}' of {OwnerType.Name}: the collection is read-only.";

    /// <summary>
    /// Throws <see cref="LazyInitializationException"/> when the session is disposed, so a queued
    /// <c>Add</c> to an unloaded collection is refused as its read would be.
    /// </summary>
    /// <param name="owner">The entity that owns the collection.</param>
    internal abstract void ThrowIfDisconnected(object owner);

    /// <summary>
    /// Creates the <see cref="LazyInitializationException"/> of a collection whose owner was evicted
    /// or whose session was cleared (ADR-0031, Decision 2, item 3).
    /// </summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>The exception, naming the owner by its key where the loader can bind it.</returns>
    internal virtual LazyInitializationException Evicted(object owner) =>
        LazyInitializationException.Evicted(typeof(TChild), Collection, owner, OwnerType);

    /// <summary>Loads the members of the owner's collection, minus those the session deleted.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <returns>
    /// The members, tracked by the session, in a list the caller becomes the owner of: a loader never
    /// returns a list it, another bag or another caller keeps, because the bag adopts it.
    /// </returns>
    internal abstract List<TChild> Load(object owner);

    internal virtual void EnsurePending(IList<TChild>? members) { }

    /// <summary>
    /// Registers an unloaded bag whose queue holds at least one member that had a row, so evicting
    /// that member removes it from the queue (ADR-0031, Decision 3).
    /// </summary>
    /// <param name="bag">The unloaded bag.</param>
    internal virtual void TrackQueuedWithRow(IQueuedRowBag<TChild> bag) { }

    /// <summary>
    /// Unregisters an unloaded bag once its queue no longer holds any member with a row, or when it
    /// loads, settles or detaches.
    /// </summary>
    /// <param name="bag">The bag.</param>
    internal virtual void UntrackQueuedWithRow(IQueuedRowBag<TChild> bag) { }

    /// <summary>
    /// Tells where a member stands with the session: a member it does not track, or tracks as new,
    /// has no row (ADR-0032, Decision 5).
    /// </summary>
    /// <param name="member">A member of a bag of this loader.</param>
    /// <returns>The standing of the member; a loader without a session answers <see cref="EntityStanding.Loaded"/>.</returns>
    internal virtual EntityStanding StandingOf(TChild member) => EntityStanding.Loaded;

    /// <summary>Loads the members of the owner's collection, asynchronously.</summary>
    /// <param name="owner">The entity that owns the collection.</param>
    /// <param name="cancellationToken">Cancels the load.</param>
    /// <returns>The members, in a list the caller becomes the owner of; see <see cref="Load"/>.</returns>
    internal abstract ValueTask<List<TChild>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    );
}
