using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Loading;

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
internal sealed class CollectionCascadePass : ICollectionVisitor
{
    private readonly ICascadeTrackers _trackers;
    private readonly List<IPersistentCollection> _touched = [];
    private readonly List<IPersistentCollection> _toLoad = [];

    private readonly List<object> _dueOwners = [];
    private readonly HashSet<object> _dueSeen = new(ReferenceEqualityComparer.Instance);

    private bool _changed;
    private bool _recordedOwners;

    public CollectionCascadePass(ICascadeTrackers trackers) => _trackers = trackers;

    /// <summary>
    /// Runs the pass: rounds over the entities of every type that owns collections, repeating while
    /// a round changed something or loaded a collection, because a cascaded child can own
    /// collections too.
    /// </summary>
    public void Run()
    {
        try
        {
            Begin();

            while (NextRound() is { } pending)
            {
                foreach (var collection in pending)
                {
                    collection.Initialize();
                }
            }

            VerifyThenMakeGuardsDue();
        }
        catch
        {
            _trackers.RejectElementWrites();

            throw;
        }
    }

    /// <summary>Runs the pass asynchronously; see <see cref="Run"/>.</summary>
    /// <param name="cancellationToken">Cancels the loads.</param>
    public async ValueTask RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            Begin();

            while (NextRound() is { } pending)
            {
                foreach (var collection in pending)
                {
                    await collection.InitializeAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            VerifyThenMakeGuardsDue();
        }
        catch
        {
            _trackers.RejectElementWrites();

            throw;
        }
    }

    /// <summary>
    /// Gets whether the last run made the guard of any owner due (ADR-0024). It is the one source of
    /// that fact: the flush walks the guard phase only when it is <see langword="true"/>, so a clean
    /// flush pays nothing for it. Valid only after <see cref="Run"/> or <see cref="RunAsync"/> in the
    /// same flush.
    /// </summary>
    public bool HasDueOwners => _dueOwners.Count != 0;

    /// <summary>Settles the collections the pass touched after a successful flush.</summary>
    public void Accepted()
    {
        ForgetDueOwners();
        _trackers.AcceptElementWrites();

        foreach (var collection in _touched)
        {
            collection.Accepted();
            collection.Touched = false;
        }

        _touched.Clear();
    }

    /// <summary>Lets go of the owners recorded by a flush that failed.</summary>
    public void Rejected()
    {
        ForgetDueOwners();
        _trackers.RejectElementWrites();
    }

    /// <summary>
    /// Drops the detached bags from what a failed flush left touched, so the pass keeps no reference
    /// to an evicted entity's collections (ADR-0031, Decision 6).
    /// </summary>
    public void ForgetDetached()
    {
        if (_touched.Count == 0)
        {
            return;
        }

        _touched.RemoveAll(static collection => collection.IsDetached);
    }

    /// <summary>Forgets everything a failed flush left behind, for a session that clears (ADR-0031, Decision 4).</summary>
    public void Clear()
    {
        ForgetDueOwners();
        _trackers.RejectElementWrites();

        foreach (var collection in _touched)
        {
            collection.Touched = false;
        }

        _touched.Clear();
        _toLoad.Clear();
    }

    /// <summary>
    /// Marks an entity for deletion for the session, and when it was new and is forgotten, cancels
    /// the inserts of the members of its collections at once, because the forgotten entity is never
    /// visited by a flush (ADR-0009, Decision 5).
    /// </summary>
    /// <typeparam name="TEntity">The entity.</typeparam>
    /// <param name="members">The entity's tracker.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="forgotten">Set to <see langword="true"/> when a pending add was forgotten from the entry table, even if <c>CascadeForgotten</c> throws.</param>
    public void Delete<TEntity>(
        ICascadeMembers<TEntity> members,
        TEntity entity,
        out bool forgotten
    )
        where TEntity : class
    {
        forgotten = members.Delete(entity);

        if (forgotten)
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
        var fieldState = CollectionField.Classify(visit, index, field);

        if (fieldState == CollectionFieldState.Untouched)
        {
            // Settle the unwritten or queued members of a read-only owner's unchanged bag once the
            // flush is over (ADR-0032, Decision 5); nothing is cascaded, linked or refused.
            if (
                visit.Mode == CascadeMode.ReadOnly
                && field is PersistentBag<TChild> { NeedsSettling: true } bag
            )
            {
                Touch(bag);
            }

            return;
        }

        var loader = visit.Loaders.Collection<TChild>(index);

        if (visit.Mode == CascadeMode.ReadOnly)
        {
            // A bag of another owner is refused as for any owner: sharing it is the error, whatever
            // the mode of the owner that holds it.
            if (fieldState == CollectionFieldState.Refused)
            {
                PersistentBag<TChild>.EnsureNotShared(field, visit.Owner, loader);
            }

            throw ReadOnlyOwnerChanged(loader, ownerId);
        }

        EnsureNonPersistingMembership(visit, loader, field);

        switch (visit.Mode)
        {
            case CascadeMode.Removed:
                RemoveMembers(loader, ref field, visit.Owner, ownerId, backReference, fieldState);

                break;
            case CascadeMode.Forgotten:
                CancelMembers(loader, field, visit.Owner);

                break;
            default:
                CascadeMembership(
                    in visit,
                    loader,
                    ref field,
                    visit.Owner,
                    ownerId,
                    backReference,
                    fieldState
                );

                break;
        }
    }

    /// <summary>
    /// Applies a many-to-many collection to its owner (ADR-0035): an owning side persists what its
    /// cascade says and writes the join rows; an inverse side writes nothing.
    /// </summary>
    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class
    {
        var bag = field as PersistentBag<TTarget>;

        // The usual loaded owner: its own bag, unchanged, costs these tests.
        if (
            visit.Mode is CascadeMode.Loaded or CascadeMode.ReadOnly
            && bag is { Modified: false, IsDetached: false }
            && ReferenceEquals(bag.Owner, visit.Owner)
            && visit.Loaders.HoldsManyToMany(index, bag.Loader)
        )
        {
            if (bag.NeedsSettling)
            {
                Touch(bag);
            }

            return;
        }

        if (visit.Mode == CascadeMode.Forgotten)
        {
            return;
        }

        var loader = (SessionJoinCollectionLoader<TTarget>)visit.Loaders.ManyToMany<TTarget>(index);

        if (visit.Mode == CascadeMode.Removed)
        {
            // Every link of a deleted owner goes, without loading them; its pairs need no write.
            if (loader.IsOwning)
            {
                _trackers.Joins.DeleteByOwner(OwnerOf(visit, loader, index));
            }

            return;
        }

        if (visit.Mode == CascadeMode.ReadOnly)
        {
            PersistentBag<TTarget>.EnsureNotShared(field, visit.Owner, loader);

            throw ReadOnlyOwnerChanged(
                loader.Collection,
                loader.OwnerType,
                visit.Host!.OwnerKey.Identify(visit.Owner)
            );
        }

        var own =
            visit.Mode == CascadeMode.Added
                ? PersistentBag<TTarget>.AdoptAdded(ref field, visit.Owner, loader)
                : PersistentBag<TTarget>.Adopt(ref field, visit.Owner, loader);

        if (!own.Modified)
        {
            return;
        }

        Touch(own);

        if (loader.IsOwning)
        {
            RecordOwnerWhenVersionDue(visit.Mode, loader, field, visit.Owner);
        }

        if ((loader.Cascade & Cascade.Persist) != 0)
        {
            Persist(own, loader);
        }
        else if (loader.IsOwning)
        {
            CheckTargets(own, loader);
        }

        loader.Join?.Collect(own, OwnerOf(visit, loader, index), _trackers.Joins);
    }

    private static JoinOwner OwnerOf<TTarget>(
        in CollectionCascade visit,
        CollectionLoader<TTarget> loader,
        int index
    )
        where TTarget : class =>
        new(
            visit.Host!,
            visit.EntryIndex,
            index,
            loader.OwnerType,
            IsAdded: visit.Mode == CascadeMode.Added
        );

    // Without Cascade.Persist nothing admits a member, so a deleted one and another tenant's are
    // refused here; an untracked one is linked by its identifier.
    private void CheckTargets<TTarget>(PersistentBag<TTarget> bag, CollectionLoader<TTarget> loader)
        where TTarget : class
    {
        if (bag.Members is not { Count: > 0 } members)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TTarget>();

        foreach (var member in members)
        {
            if (member is null || bag.IsUnwritten(member))
            {
                continue;
            }

            if (tracker.StandingOf(member) == EntityStanding.Removed)
            {
                throw DeletedMember(loader);
            }

            if (tracker.RequiresMembershipVerification)
            {
                tracker.EnsureMembership(member, TenantOperations.CascadeMembership);
            }
        }
    }

    /// <summary>Visits an element collection field of an owner (ADR-0036).</summary>
    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (visit.Mode == CascadeMode.Forgotten)
        {
            return;
        }

        if (visit.Loaders is not IElementCollectionLoaders elementLoaders)
        {
            throw new InvalidOperationException(
                $"The association loaders for '{visit.Owner.GetType().FullName}' do not support element collections."
            );
        }

        var loader = elementLoaders.ElementCollection<TElement>(index);

        if (visit.Mode == CascadeMode.ReadOnly)
        {
            PersistentElementBag<TElement>.EnsureNotShared(field, visit.Owner, loader);

            if (
                field
                    is not PersistentElementBag<TElement>
                    {
                        Modified: false,
                        IsDetached: false,
                    } clean
                || !ReferenceEquals(clean.Loader, loader)
            )
            {
                throw ReadOnlyOwnerChanged(loader.Collection, loader.OwnerType, ownerId);
            }

            return;
        }

        if (visit.ElementWrites is not { } elementWrites)
        {
            throw new InvalidOperationException(
                $"Element collection '{loader.Collection}' of '{loader.OwnerType.FullName}' has no write recorder attached."
            );
        }

        if (visit.Mode == CascadeMode.Removed)
        {
            PersistentElementBag<TElement>.EnsureNotShared(field, visit.Owner, loader);
            elementWrites.RecordDelete(visit.EntryIndex, index);

            return;
        }

        var bag =
            visit.Mode == CascadeMode.Added
                ? PersistentElementBag<TElement>.AdoptAdded(ref field, visit.Owner, loader)
                : PersistentElementBag<TElement>.Adopt(ref field, visit.Owner, loader);

        if (!bag.Modified)
        {
            return;
        }

        if (OwnerVersionChange.IsElementDue(visit.Mode, loader, field) && _dueSeen.Add(visit.Owner))
        {
            _dueOwners.Add(visit.Owner);
            _recordedOwners = true;
        }

        elementWrites.RecordMembership(
            visit.EntryIndex,
            index,
            bag,
            ownerIsAdded: visit.Mode == CascadeMode.Added
        );
    }

    /// <summary>
    /// The refusal of a changed collection of a read-only owner (ADR-0032, Decision 4): the change
    /// would be lost, so the flush fails before it writes anything. A promotion takes the change as
    /// the baseline (Decision 5), so only a change made once the owner is writable is written. An
    /// owner mapped <c>Mutable(false)</c> is never writable (Decision 7).
    /// </summary>
    private static InvalidOperationException ReadOnlyOwnerChanged<TChild, TOwnerId>(
        CollectionLoader<TChild> loader,
        TOwnerId ownerId
    )
        where TChild : class
        where TOwnerId : notnull =>
        ReadOnlyOwnerChanged(loader.Collection, loader.OwnerType, ownerId);

    private static InvalidOperationException ReadOnlyOwnerChanged<TOwnerId>(
        string collection,
        Type ownerType,
        TOwnerId ownerId
    )
        where TOwnerId : notnull =>
        new(
            $"The collection '{collection}' of the read-only '{ownerType.FullName}' with identifier '{ownerId}' was changed, but a read-only entity is never written, "
                + "and a change made while it is read-only is not written once it becomes writable either. "
                + "To write a change to its collections, make the owner writable first (ISession.SetReadOnly(owner, false), or a writable read of it), then make the change; "
                + "an owner mapped Mutable(false) is always read-only, so its collections change only before its insert."
        );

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
            var unadmitted = CollectionMembership.BagOfUnadmittedMembers(
                visit.Mode,
                persists,
                field
            );

            foreach (var member in members)
            {
                if (!CollectionMembership.IsNeverWritten(unadmitted, member, tracker))
                {
                    tracker.EnsureMembership(member, operation);
                }
            }
        }
    }

    /// <summary>Forgets what the previous pass touched, then starts this one.</summary>
    private void Begin()
    {
        ForgetDueOwners();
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
        _trackers.ResetElementWrites();
        _trackers.CascadeCollections(this);

        var pending = _toLoad.ToArray();

        return pending.Length == 0 && !_changed ? null : pending;
    }

    /// <summary>The cascade of an owner that is new or loaded: persist what was added, delete the orphans.</summary>
    private void CascadeMembership<TChild, TOwnerId>(
        in CollectionCascade visit,
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference,
        CollectionFieldState fieldState
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        var bag = OwnBag(loader, ref field, owner, fieldState);

        if (!bag.Modified)
        {
            // Settle the members the session wrote since the last flush or promotion once this flush
            // is over, and link the unwritten ones it inserts to this collection's owner: a bag
            // with neither pays only these checks.
            if (bag.NeedsSettling)
            {
                Touch(bag);

                if (bag.HoldsUnwritten)
                {
                    LinkInsertedMembers(bag, loader);
                }
            }

            return;
        }

        RecordOwnerWhenVersionDue(visit.Mode, loader, field, owner);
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

    /// <summary>
    /// Links to the owner the members of an unmodified bag that no row holds and the session
    /// inserts by itself (the application added them to the session): the cascade does not admit
    /// them, so nothing else tells the key-owning collection (ADR-0019) that one holds them.
    /// </summary>
    private void LinkInsertedMembers<TChild>(
        PersistentBag<TChild> bag,
        CollectionLoader<TChild> loader
    )
        where TChild : class
    {
        if (loader.OwnedKey is null)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();

        foreach (var member in bag.Unwritten())
        {
            if (tracker.StandingOf(member) == EntityStanding.New)
            {
                Link(loader, bag, member);
            }
        }
    }

    /// <summary>
    /// Records an owner whose collection changed membership (ADR-0024): the list stays empty for a
    /// flush with no such change, so nothing is paid for it.
    /// </summary>
    private void RecordOwnerWhenVersionDue<TChild>(
        CascadeMode mode,
        CollectionLoader<TChild> loader,
        IList<TChild> field,
        object owner
    )
        where TChild : class
    {
        if (OwnerVersionChange.IsDue(mode, loader, field) && _dueSeen.Add(owner))
        {
            _dueOwners.Add(owner);
            _recordedOwners = true;
        }
    }

    /// <summary>
    /// Ends a run: the verification that can throw comes first, so a failed run has marked nothing, and
    /// the guards are made due last (ADR-0024).
    /// </summary>
    private void VerifyThenMakeGuardsDue()
    {
        if (!_recordedOwners)
        {
            _trackers.VerifyOwnerLinks();

            return;
        }

        try
        {
            _trackers.VerifyOwnerLinks();
        }
        catch
        {
            ForgetDueOwners();

            throw;
        }

        MakeGuardsDue();
    }

    /// <summary>
    /// Makes the guard of each recorded owner due, once the rounds are over and the owners' states are
    /// settled, and keeps only the owners a tracker took: an unversioned owner has no guard.
    /// </summary>
    private void MakeGuardsDue()
    {
        var kept = 0;

        for (var position = 0; position < _dueOwners.Count; position++)
        {
            var owner = _dueOwners[position];

            if (_trackers.MarkVersionDue(owner))
            {
                _dueOwners[kept++] = owner;
            }
        }

        _dueOwners.RemoveRange(kept, _dueOwners.Count - kept);
    }

    /// <summary>Lets go of the owners recorded by the last run: nothing is retained between flushes.</summary>
    private void ForgetDueOwners()
    {
        if (!_recordedOwners)
        {
            return;
        }

        _recordedOwners = false;
        _dueOwners.Clear();
        _dueSeen.Clear();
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
            var standing = tracker.StandingOf(child);

            switch (standing)
            {
                case EntityStanding.Removed:
                    if (bag.Modified && CollectionMembership.RefusesRemovedMember(standing))
                    {
                        throw DeletedMember(loader);
                    }

                    break;
                case EntityStanding.Untracked:
                    // Admit only after every tracked member has passed validation, even when it
                    // appears after a new member. Duplicate instances become tracked on admission.
                    break;
                default:
                    tracker.EnsureMembership(child, TenantOperations.CascadeMembership);

                    Link(loader, bag, child);

                    break;
            }
        }

        var candidates = new NewMemberCandidates<TChild>(members, tracker, bag);

        while (candidates.Next() is { } child)
        {
            tracker.Add(child);
            Link(loader, bag, child);
            _changed = true;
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
        if (bag.Snapshot().IsEmpty)
        {
            return;
        }

        var tracker = _trackers.MembersOf<TChild>();
        var orphans = new OrphanCandidates<TChild>(bag, tracker);

        while (orphans.Next() is { } member)
        {
            if (isDeletable?.Invoke(member) ?? true)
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
        Func<TChild, BackReference<TOwnerId>>? backReference,
        CollectionFieldState fieldState
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        var removesMembers = (loader.Cascade & Cascade.Remove) != 0;

        if (!removesMembers && !loader.KeepsSnapshot)
        {
            return;
        }

        var bag = OwnBag(loader, ref field, owner, fieldState);

        if (removesMembers && !bag.IsInitialized)
        {
            _toLoad.Add(bag);

            return;
        }

        CheckOwners(bag, loader, ownerStays: false);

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

        Delete(tracker, child, out _);
        _changed = true;
    }

    private static PersistentBag<TChild> OwnBag<TChild>(
        CollectionLoader<TChild> loader,
        ref IList<TChild> field,
        object owner,
        CollectionFieldState fieldState
    )
        where TChild : class
    {
        // A replaced list. Under orphan deletion the old members' fate is unknown, which NHibernate
        // refuses too; otherwise the new list is the collection and the old rows stay. A new owner
        // has no old rows, so there is nothing to orphan.
        if (fieldState == CollectionFieldState.Refused && field is not PersistentBag<TChild>)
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

            if (
                CollectionMembership.RefusesBackReference(
                    bag.Modified,
                    child,
                    ownerId,
                    backReference
                )
            )
            {
                throw BackReferenceMissing(loader, child, ownerId, backReference(child));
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
    private void CheckOwners<TChild>(
        PersistentBag<TChild> bag,
        CollectionLoader<TChild> loader,
        bool ownerStays = true
    )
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

            if (
                CollectionMembership.RefusesOwnerMember(
                    bag.Modified || !ownerStays,
                    child,
                    bag.Owner,
                    tracker,
                    links
                )
            )
            {
                var standing = tracker.StandingOf(child);
                var linked = links.OwnerOf(child);

                if (standing == EntityStanding.New)
                {
                    ThrowIfUnseen(loader, links, child, bag.Owner, key);
                }

                if (CollectionMembership.HasUnknownOwner(standing, linked))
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

                if (CollectionMembership.IsAnotherOwner(linked, bag.Owner))
                {
                    throw Refusal(loader, child, bag.Owner, linked, key);
                }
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

    /// <summary>The members an owner holds in memory: those of its own list or bag, never another owner's.</summary>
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
        if (CollectionMembership.IsUnseen(child, links))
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
