using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The cascade pass of a flush (ADR-0009, Decision 5): it turns collection membership into <c>Add</c>
/// and <c>Delete</c> calls on the session's trackers before the writes are marked. One instance per
/// session; the tracker of each entity type that owns collections visits its entities, handing each
/// the <see cref="CollectionCascade"/> value that tells how the owner stands.
/// </summary>
/// <remarks>
/// <para>
/// CPU-only, round after round: a delete cascade that needs an unloaded collection does not load it
/// inside the round, the round lists it and the pass loads it between rounds, so <see cref="Run"/>
/// and <see cref="RunAsync"/> differ only in how they load. The pass is idempotent: a retry after a
/// failed flush finds every entry it added or removed already in place.
/// </para>
/// <para>Not thread-safe, like the session.</para>
/// </remarks>
internal sealed class CollectionCascadePass
{
    private readonly ICascadeTrackers _trackers;
    private readonly List<IPersistentCollection> _touched = [];
    private readonly List<IPersistentCollection> _toLoad = [];

    private bool _changed;

    public CollectionCascadePass(ICascadeTrackers trackers, bool readOnly = false)
    {
        _trackers = trackers;
        IsReadOnly = readOnly;
    }

    /// <summary>Gets whether visits inspect in-memory state without performing the cascade.</summary>
    public bool IsReadOnly { get; }

    /// <summary>Gets whether read-only visits found a collection write.</summary>
    public bool HasWrites { get; private set; }

    /// <summary>
    /// Runs the pass: rounds over the entities of every type that owns collections, repeating while
    /// a round changed something or loaded a collection, because a cascaded child can own
    /// collections too.
    /// </summary>
    public void Run()
    {
        Begin();

        while (NextRound() is { } pending)
        {
            foreach (var collection in pending)
            {
                collection.Initialize();
            }
        }

        _trackers.VerifyOwnerLinks();
    }

    /// <summary>Runs the pass asynchronously; see <see cref="Run"/>.</summary>
    /// <param name="cancellationToken">Cancels the loads.</param>
    public async ValueTask RunAsync(CancellationToken cancellationToken)
    {
        Begin();

        while (NextRound() is { } pending)
        {
            foreach (var collection in pending)
            {
                await collection.InitializeAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        _trackers.VerifyOwnerLinks();
    }

    /// <summary>Settles the collections the pass touched after a successful flush.</summary>
    public void Accepted()
    {
        foreach (var collection in _touched)
        {
            collection.Accepted();
            collection.Touched = false;
        }

        _touched.Clear();
    }

    /// <summary>Starts the visit of one entity's collections.</summary>
    /// <param name="owner">The entity whose collections are visited.</param>
    /// <param name="mode">Where the entity stands, which decides what its collections cascade.</param>
    /// <param name="loaders">The session's loaders for the entity's type.</param>
    /// <returns>The value the entity's generated persistence hands each collection field to.</returns>
    public CollectionCascade Enter(object owner, CascadeMode mode, ICollectionLoaders loaders) =>
        new(this, owner, mode, loaders);

    /// <summary>
    /// Marks an entity for deletion for the session, and when it was new and is forgotten, cancels
    /// the inserts of the members of its collections at once, because the forgotten entity is never
    /// visited by a flush (ADR-0009, Decision 5).
    /// </summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="members">The entity's tracker.</param>
    /// <param name="entity">The entity.</param>
    public void Delete<TEntity>(ICascadeMembers<TEntity> members, TEntity entity)
        where TEntity : class
    {
        if (members.Delete(entity))
        {
            members.CascadeForgotten(entity, this);
        }
    }

    /// <summary>Applies one collection's cascade to its owner; see <c>CollectionCascade.Visit</c>.</summary>
    public void Visit<TChild, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TChild> field,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (IsReadOnly)
        {
            Inspect(visit, index, field);

            return;
        }

        if (IsUntouched(visit, index, field))
        {
            return;
        }

        var loader = visit.Loaders.Collection<TChild>(index);

        EnsureNonPersistingMembership(visit, loader, field);

        switch (visit.Mode)
        {
            case CascadeMode.Removed:
                RemoveMembers(loader, ref field, visit.Owner, ownerId, backReference);

                break;
            case CascadeMode.Forgotten:
                CancelMembers(loader, field, visit.Owner);

                break;
            default:
                CascadeMembership(
                    loader,
                    ref field,
                    visit.Owner,
                    visit.Mode == CascadeMode.Added,
                    ownerId,
                    backReference
                );

                break;
        }
    }

    private void Inspect<TChild>(in CollectionCascade visit, int index, IList<TChild> field)
        where TChild : class
    {
        if (HasWrites || visit.Mode is not (CascadeMode.Loaded or CascadeMode.Added))
        {
            return;
        }

        if (field is PersistentBag<TChild> { Modified: false })
        {
            return;
        }

        var loader = visit.Loaders.Collection<TChild>(index);
        var members = MembersOf(field, visit.Owner);
        var tracker = _trackers.ExistingMembersOf<TChild>();

        if ((loader.Cascade & Cascade.Persist) != 0 && members is not null)
        {
            foreach (var member in members)
            {
                if (tracker is null || tracker.StandingOf(member) == EntityStanding.Untracked)
                {
                    HasWrites = true;

                    return;
                }
            }
        }

        if (!loader.KeepsSnapshot || field is not PersistentBag<TChild> bag || tracker is null)
        {
            return;
        }

        var current = new HashSet<TChild>(members ?? [], ReferenceEqualityComparer.Instance);

        foreach (var member in bag.Snapshot())
        {
            if (!current.Contains(member) && tracker.StandingOf(member) != EntityStanding.Untracked)
            {
                HasWrites = true;

                return;
            }
        }
    }

    private void EnsureNonPersistingMembership<TChild>(
        in CollectionCascade visit,
        CollectionLoader<TChild> loader,
        IList<TChild> field
    )
        where TChild : class
    {
        var ownerStays = visit.Mode is CascadeMode.Added or CascadeMode.Loaded;
        var persists = (loader.Cascade & Cascade.Persist) != 0;

        if (ownerStays && persists && field is not PersistentBag<TChild> { Modified: false })
        {
            // Persist verifies existing members and admits new ones only after back-references.
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();

        if (tracker.RequiresMembershipVerification && MembersOf(field, visit.Owner) is { } members)
        {
            var operation = MembershipOperation(ownerStays, persists);

            foreach (var member in members)
            {
                tracker.EnsureMembership(member, operation);
            }
        }
    }

    /// <summary>Forgets what the previous pass touched, then starts this one.</summary>
    private void Begin()
    {
        _trackers.ResetNewOwnerLinks();

        foreach (var collection in _touched)
        {
            collection.Touched = false;
        }

        _touched.Clear();
    }

    /// <summary>Runs one round over the entities.</summary>
    /// <returns>The uninitialized collections of removed owners it asks to load, none when the round found nothing to load or change; <see langword="null"/> when the pass is done.</returns>
    private IPersistentCollection[]? NextRound()
    {
        _changed = false;
        _toLoad.Clear();
        _trackers.CascadeCollections(this);

        var pending = _toLoad.ToArray();

        return pending.Length == 0 && !_changed ? null : pending;
    }

    /// <summary>The cascade of an owner that is new or loaded: persist what was added, delete the orphans.</summary>
    private void CascadeMembership<TChild, TOwnerId>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner,
        bool ownerIsNew,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        var bag = OwnBag(loader, ref field, owner, ownerIsNew);

        if (!bag.Modified)
        {
            return;
        }

        Touch(bag);
        CheckBackReferences(bag, loader, ownerId, backReference);
        CheckOwners(bag, loader);

        if ((loader.Cascade & Cascade.Persist) != 0)
        {
            Persist(bag, loader);
        }

        if (loader.KeepsSnapshot)
        {
            DeleteOrphans(bag);
        }
    }

    private void Touch<TChild>(PersistentBag<TChild> bag)
        where TChild : class
    {
        if (bag.Touched)
        {
            return;
        }

        bag.Touched = true;
        _touched.Add(bag);
    }

    private void Persist<TChild>(PersistentBag<TChild> bag, CollectionLoader<TChild> loader)
        where TChild : class
    {
        if (bag.Members is not { Count: > 0 } members)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            var child = members[position];

            switch (tracker.StandingOf(child))
            {
                case EntityStanding.Removed:
                    throw DeletedMember(loader);
                case EntityStanding.Untracked:
                    tracker.Add(child);
                    Link(loader, bag, child);
                    _changed = true;

                    break;
                default:

                    if (tracker.RequiresMembershipVerification)
                    {
                        tracker.EnsureMembership(child, TenantOperations.CascadeMembership);
                    }

                    Link(loader, bag, child);

                    break;
            }
        }
    }

    /// <summary>
    /// Deletes the members the collection held at its snapshot and no longer holds. A member the
    /// session does not track was never loaded nor inserted by it (a collection without a Persist
    /// cascade can hold one the domain added), so it has no row to delete.
    /// </summary>
    private void DeleteOrphans<TChild>(
        PersistentBag<TChild> bag,
        Func<TChild, bool>? isDeletable = null
    )
        where TChild : class
    {
        var snapshot = bag.Snapshot();

        if (snapshot.IsEmpty)
        {
            return;
        }

        var current = new HashSet<TChild>(bag.Members ?? [], ReferenceEqualityComparer.Instance);
        var tracker = _trackers.MembersOf<TChild>();

        foreach (var member in snapshot)
        {
            if (
                !current.Contains(member)
                && tracker.StandingOf(member) != EntityStanding.Untracked
                && (isDeletable?.Invoke(member) ?? true)
            )
            {
                DeleteMember(tracker, member);
            }
        }
    }

    /// <summary>
    /// The delete cascade of a removed owner: its members are deleted, the collection loaded
    /// between rounds if it is not, and so are the orphans the collection held when it was loaded
    /// or last flushed, whether or not it cascades Remove. A member the session does not track was
    /// not loaded and not inserted, whether the collection was read or not (a member queued on an
    /// unloaded collection, or added to a loaded one), so there is no row to delete.
    /// </summary>
    private void RemoveMembers<TChild, TOwnerId>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        var removesMembers = (loader.Cascade & Cascade.Remove) != 0;

        if (!removesMembers && !loader.KeepsSnapshot)
        {
            return;
        }

        var bag = OwnBag(loader, ref field, owner, ownerIsNew: false);

        if (removesMembers && !bag.IsInitialized)
        {
            _toLoad.Add(bag);

            return;
        }

        CheckOwners(bag, loader);

        if (removesMembers)
        {
            DeleteTrackedMembers(bag, ownerId, backReference);
        }

        if (loader.KeepsSnapshot)
        {
            DeleteOrphans(bag, member => StillBelongsTo(member, ownerId, backReference));
        }
    }

    /// <summary>Whether a member's back-reference still names the owner: one the domain re-pointed to another parent is that parent's row to keep.</summary>
    private static bool StillBelongsTo<TChild, TOwnerId>(
        TChild member,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        backReference is null || backReference(member).Names(ownerId);

    private void DeleteTrackedMembers<TChild, TOwnerId>(
        PersistentBag<TChild> bag,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (bag.Members is not { } members)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            var member = members[position];

            if (
                tracker.StandingOf(member) != EntityStanding.Untracked
                && StillBelongsTo(member, ownerId, backReference)
            )
            {
                DeleteMember(tracker, member);
            }
        }
    }

    /// <summary>
    /// The delete cascade of an owner that was new and is forgotten: no row exists, so only the
    /// members the session tracks as new are deleted (forgotten, their inserts cancelled) and
    /// nothing loads or throws. A loaded member the domain moved into the owner keeps its row.
    /// </summary>
    private void CancelMembers<TChild>(
        CollectionLoader<TChild> loader,
        IList<TChild> field,
        object owner
    )
        where TChild : class
    {
        if ((loader.Cascade & Cascade.Remove) == 0)
        {
            return;
        }

        var members = MembersOf(field, owner);

        if (members is null)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();
        var links = loader.OwnedKey is null ? null : _trackers.OwnerLinksOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            var member = members[position];

            if (tracker.StandingOf(member) != EntityStanding.New)
            {
                continue;
            }

            if (links is not null)
            {
                ThrowIfUnseen(loader, links, member, owner, loader.OwnedKey!);
            }

            DeleteMember(tracker, member);
        }
    }

    private void DeleteMember<TChild>(ICascadeMembers<TChild> tracker, TChild child)
        where TChild : class
    {
        if (tracker.StandingOf(child) == EntityStanding.Removed)
        {
            return;
        }

        Delete(tracker, child);
        _changed = true;
    }

    private static PersistentBag<TChild> OwnBag<TChild>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner,
        bool ownerIsNew
    )
        where TChild : class
    {
        // A replaced list. Under orphan deletion the old members' fate is unknown, which NHibernate
        // refuses too; otherwise the new list is the collection and the old rows stay. A new owner
        // has no old rows, so there is nothing to orphan.
        if (field is not PersistentBag<TChild> && loader.KeepsSnapshot && !ownerIsNew)
        {
            throw Replaced(loader, owner);
        }

        return PersistentBag<TChild>.Adopt(ref field, owner, loader);
    }

    /// <summary>The "set both sides" check (ADR-0009, Decision 4): every member of a modified collection points back at its owner, whatever the cascade.</summary>
    private static void CheckBackReferences<TChild, TOwnerId>(
        PersistentBag<TChild> bag,
        CollectionLoader<TChild> loader,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (backReference is null || bag.Members is not { Count: > 0 } members)
        {
            return;
        }

        for (var position = 0; position < members.Count; position++)
        {
            var child = members[position];
            var key = backReference(child);

            if (!key.Names(ownerId))
            {
                throw BackReferenceMissing(loader, child, ownerId, key);
            }
        }
    }

    /// <summary>Links a member the collection admits to its owner, when the collection owns the key (ADR-0019).</summary>
    private void Link<TChild>(
        CollectionLoader<TChild> loader,
        PersistentBag<TChild> bag,
        TChild child
    )
        where TChild : class
    {
        if (loader.OwnedKey is not { } key)
        {
            return;
        }

        var links = _trackers.OwnerLinksOf<TChild>();

        if (!links.TryLinkOwner(child, bag.Owner, key, out var linked))
        {
            throw Refusal(loader, child, bag.Owner, linked, key);
        }
    }

    /// <summary>
    /// The owner check of a key-owning collection (ADR-0019, Decision 5): a tracked member must be
    /// linked to this collection's owner. A member of another owner cannot move, and a loaded one
    /// whose owner the session does not know (it came from a query of its own) is refused until a
    /// load of the collection has returned it.
    /// </summary>
    private void CheckOwners<TChild>(PersistentBag<TChild> bag, CollectionLoader<TChild> loader)
        where TChild : class
    {
        if (loader.OwnedKey is not { } key || bag.Members is not { Count: > 0 } members)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();
        var links = _trackers.OwnerLinksOf<TChild>();

        for (var position = 0; position < members.Count; position++)
        {
            var child = members[position];
            var standing = tracker.StandingOf(child);

            if (standing is EntityStanding.Untracked or EntityStanding.Removed)
            {
                continue;
            }

            if (standing == EntityStanding.New)
            {
                ThrowIfUnseen(loader, links, child, bag.Owner, key);
            }

            var linked = links.OwnerOf(child);

            if (linked is null && standing == EntityStanding.Loaded)
            {
                // A loaded member with no link was not returned by any load of a collection. In an
                // uninitialized bag the load to come may still return it; in an initialized one the
                // load already ran, so its row belongs to another owner.
                throw bag.IsInitialized
                    ? Refusal(loader, child, bag.Owner, null, key)
                    : OwnerChangeRefusal.UnknownOwner(
                        typeof(TChild).Name,
                        links.IdentifierOf(child),
                        loader.OwnerType.Name,
                        loader.Collection,
                        bag.Owner,
                        key
                    );
            }

            if (linked is not null && !ReferenceEquals(linked, bag.Owner))
            {
                throw Refusal(loader, child, bag.Owner, linked, key);
            }
        }
    }

    /// <summary>Names the verification by what can still be done about a refusal.</summary>
    private static string MembershipOperation(bool ownerStays, bool persists)
    {
        if (!ownerStays)
        {
            return TenantOperations.RemovedOwnerMembership;
        }

        return persists
            ? TenantOperations.CascadeMembership
            : TenantOperations.CollectionMembership;
    }

    /// <summary>
    /// The fast path of a clean flush (benchmark note 0013): the field of a loaded owner still holds
    /// its own bag, of this session, unmodified and never read, so the cascade has nothing to
    /// persist, orphan or verify (an unread bag has no member to verify). Anything else, a replaced
    /// or shared list included, takes the full visit.
    /// </summary>
    private static bool IsUntouched<TChild>(
        in CollectionCascade visit,
        int index,
        IList<TChild> field
    )
        where TChild : class =>
        visit.Mode == CascadeMode.Loaded
        && field is PersistentBag<TChild> { Modified: false, Members: null } bag
        && ReferenceEquals(bag.Owner, visit.Owner)
        && visit.Loaders.Holds(index, bag.Loader);

    /// <summary>The members a forgotten owner holds in memory: those of its own list or bag, never another owner's.</summary>
    private static IList<TChild>? MembersOf<TChild>(IList<TChild> field, object owner)
        where TChild : class =>
        field switch
        {
            PersistentBag<TChild> bag => ReferenceEquals(bag.Owner, owner) ? bag.Members : null,
            _ => field,
        };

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

    /// <summary>Refuses a new member that is an unseen delete: deleting it would send a DELETE by identifier of a row whose owner nobody verified.</summary>
    private static void ThrowIfUnseen<TChild>(
        CollectionLoader<TChild> loader,
        IOwnerLinks<TChild> links,
        TChild child,
        object owner,
        ICollectionOwnerKey key
    )
        where TChild : class
    {
        if (links.WasDeletedUnseen(child))
        {
            throw OwnerChangeRefusal.UnseenChild(
                typeof(TChild).Name,
                links.IdentifierOf(child),
                loader.OwnerType.Name,
                loader.Collection,
                owner,
                key
            );
        }
    }

    private InvalidOperationException Refusal<TChild>(
        CollectionLoader<TChild> loader,
        TChild child,
        object owner,
        object? linked,
        ICollectionOwnerKey key
    )
        where TChild : class
    {
        var id = _trackers.OwnerLinksOf<TChild>().IdentifierOf(child);
        var isNew = _trackers.MembersOf<TChild>().StandingOf(child) == EntityStanding.New;

        return linked is not null && isNew
            ? OwnerChangeRefusal.AlreadyInAnotherCollection(
                typeof(TChild).Name,
                id,
                loader.OwnerType.Name,
                loader.Collection,
                linked,
                owner,
                key
            )
            : OwnerChangeRefusal.BelongsToAnotherOwner(
                typeof(TChild).Name,
                id,
                loader.OwnerType.Name,
                loader.Collection,
                linked,
                owner,
                key
            );
    }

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
