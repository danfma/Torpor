using System;
using System.Collections.Generic;
using System.ComponentModel;
using Torpor.Mapping;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The cascade pass of a flush (ADR-0009, Decision 5): it turns collection membership into <c>Add</c>
/// and <c>Delete</c> calls on the session's trackers before the writes are marked. One instance per
/// session; the tracker of each entity type that owns collections visits its entities, and generated
/// persistence hands over each collection field through <see cref="Visit{TChild, TOwnerId}"/>.
/// </summary>
/// <remarks>
/// <para>
/// CPU-only: a delete cascade that needs an unloaded collection does not load it here, it asks the
/// session to (<see cref="TakeUninitialized"/>) and the pass is repeated, so the sync and async
/// flushes differ only in how they load. The pass is idempotent: a retry after a failed flush finds
/// every entry it added or removed already in place.
/// </para>
/// <para>Not thread-safe, like the session. Public only because generated code names it.</para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CollectionCascade
{
    private readonly ICascadeTrackers _trackers;
    private readonly List<IPersistentCollection> _touched = [];
    private readonly List<IPersistentCollection> _toLoad = [];

    private object? _owner;
    private bool _ownerRemoved;
    private AssociationLoaders? _loaders;
    private bool _changed;

    internal CollectionCascade(ICascadeTrackers trackers) => _trackers = trackers;

    /// <summary>Starts a pass: forgets the collections the previous one touched.</summary>
    internal void Begin() => _touched.Clear();

    /// <summary>Starts a round over the entities.</summary>
    internal void BeginRound()
    {
        _changed = false;
        _toLoad.Clear();
    }

    /// <summary>Gets whether the round added or deleted an entry, so another round may find more to cascade.</summary>
    internal bool Changed => _changed;

    /// <summary>Takes the collections the last round could not read because they are not loaded.</summary>
    /// <returns>The uninitialized collections of removed owners whose members must be deleted.</returns>
    internal IPersistentCollection[] TakeUninitialized()
    {
        var pending = _toLoad.ToArray();

        _toLoad.Clear();

        return pending;
    }

    /// <summary>Settles the collections the pass touched after a successful flush.</summary>
    internal void Accepted()
    {
        foreach (var collection in _touched)
        {
            collection.Accepted();
        }

        _touched.Clear();
    }

    /// <summary>Tells the pass which entity the next <see cref="Visit{TChild, TOwnerId}"/> calls belong to.</summary>
    /// <param name="owner">The entity whose collections are visited.</param>
    /// <param name="removed">Whether the entity is marked for deletion.</param>
    /// <param name="loaders">The session's loaders for the entity's type.</param>
    internal void Enter(object owner, bool removed, AssociationLoaders loaders)
    {
        _owner = owner;
        _ownerRemoved = removed;
        _loaders = loaders;
    }

    /// <summary>
    /// Applies the collection's cascade to its owner's current state: persists, orphans and
    /// removes as the mapping says. Called by generated persistence for each collection field.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <typeparam name="TOwnerId">The identifier type of the owner.</typeparam>
    /// <param name="index">The position of the collection among the owner's one-to-many edges.</param>
    /// <param name="field">The collection field of the owner.</param>
    /// <param name="ownerId">The key of the owner.</param>
    /// <param name="backReference">Reads the key a member's back-reference holds.</param>
    /// <exception cref="InvalidOperationException">
    /// A member does not point back at the owner, a deleted member is still in a modified cascading
    /// collection, the field was replaced under orphan deletion, or two owners share a list.
    /// </exception>
    public void Visit<TChild, TOwnerId>(
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>> backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        var owner = _owner!;
        var loader = _loaders!.Collection<TChild>(index);

        if (loader.Cascade == Cascade.None)
        {
            return;
        }

        if (_ownerRemoved)
        {
            RemoveMembers(loader, ref field, owner);

            return;
        }

        var bag = OwnBag(loader, ref field, owner);

        if (!bag.Modified)
        {
            return;
        }

        _touched.Add(bag);

        if ((loader.Cascade & Cascade.Persist) != 0)
        {
            Persist(bag, loader, ownerId, backReference);
        }

        if (loader.KeepsSnapshot)
        {
            DeleteOrphans(bag);
        }
    }

    private static PersistentBag<TChild> OwnBag<TChild>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner
    )
        where TChild : class
    {
        if (field is PersistentBag<TChild> bag)
        {
            return ReferenceEquals(bag.Owner, owner)
                ? bag
                : throw PersistentBag<TChild>.SharedCollection(bag, owner, loader);
        }

        // A replaced list. Under orphan deletion the old members' fate is unknown, which NHibernate
        // refuses too; otherwise the new list is the collection and the old rows stay.
        if (loader.KeepsSnapshot)
        {
            throw Replaced(loader, owner);
        }

        PersistentBag<TChild>.Adopt(ref field, owner, loader);

        return (PersistentBag<TChild>)field;
    }

    private void Persist<TChild, TOwnerId>(
        PersistentBag<TChild> bag,
        CollectionLoader<TChild> loader,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>> backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (bag.Members is not { Count: > 0 } members)
        {
            return;
        }

        var tracker = _trackers.TrackerOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            var child = members[position];
            var key = backReference(child);

            if (!key.Names(ownerId))
            {
                throw BackReferenceMissing(loader, child, ownerId, key);
            }

            switch (tracker.StandingOf(child))
            {
                case EntityStanding.Removed:
                    throw DeletedMember(loader);
                case EntityStanding.Untracked:
                    tracker.Add(child);
                    _changed = true;

                    break;
            }
        }
    }

    private void DeleteOrphans<TChild>(PersistentBag<TChild> bag)
        where TChild : class
    {
        var snapshot = bag.Snapshot();

        if (snapshot.IsEmpty)
        {
            return;
        }

        var current = new HashSet<TChild>(bag.Members ?? [], ReferenceEqualityComparer.Instance);
        var tracker = _trackers.TrackerOf<TChild>();

        foreach (var member in snapshot)
        {
            if (!current.Contains(member))
            {
                Delete(tracker, member);
            }
        }
    }

    private void RemoveMembers<TChild>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner
    )
        where TChild : class
    {
        if ((loader.Cascade & Cascade.Remove) == 0)
        {
            return;
        }

        IList<TChild>? members = field;

        if (field is PersistentBag<TChild> bag && ReferenceEquals(bag.Owner, owner))
        {
            if (!bag.IsInitialized)
            {
                _toLoad.Add(bag);

                return;
            }

            members = bag.Members;
        }

        if (members is null)
        {
            return;
        }

        var tracker = _trackers.TrackerOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            Delete(tracker, members[position]);
        }
    }

    private void Delete<TChild>(EntityTracker<TChild> tracker, TChild child)
        where TChild : class
    {
        if (tracker.StandingOf(child) == EntityStanding.Removed)
        {
            return;
        }

        tracker.Delete(child);
        _changed = true;
    }

    private static InvalidOperationException BackReferenceMissing<TChild, TOwnerId>(
        CollectionLoader<TChild> loader,
        TChild child,
        TOwnerId ownerId,
        BackReference<TOwnerId> key
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        new(
            $"A {typeof(TChild).Name} in the collection '{loader.Collection}' of {loader.OwnerType.Name} '{ownerId}' does not point back at it: "
                + $"its reference to the {loader.OwnerType.Name} is {key}. Set both sides of the association before flushing "
                + $"(the {typeof(TChild).Name} writes the key, not the collection)."
        );

    private static InvalidOperationException DeletedMember<TChild>(CollectionLoader<TChild> loader)
        where TChild : class =>
        new(
            $"A {typeof(TChild).Name} that the session deleted is still in the collection '{loader.Collection}' of {loader.OwnerType.Name}, "
                + "which cascades Persist and would save it again. Remove it from the collection too."
        );

    private static InvalidOperationException Replaced<TChild>(
        CollectionLoader<TChild> loader,
        object owner
    )
        where TChild : class =>
        new(
            $"The collection '{loader.Collection}' of {owner.GetType().Name} was replaced by another list, but it deletes orphans: "
                + "the members of the old collection would no longer be referenced. Change the collection in place with Clear, Add and Remove."
        );
}
