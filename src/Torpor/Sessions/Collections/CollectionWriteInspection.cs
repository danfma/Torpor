using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>Inspects collection writes without loading, attaching, admitting or deleting members.</summary>
internal sealed class CollectionWriteInspection(ICascadeTrackers trackers) : ICollectionInspection
{
    private bool _membershipChanged;

    public bool HasWrites { get; private set; }

    public bool IsComplete => HasWrites;

    public void CountOwnerVersionWrite(bool ownerIsVersioned)
    {
        if (_membershipChanged && ownerIsVersioned)
        {
            HasWrites = true;
        }

        _membershipChanged = false;
    }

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
        if (HasWrites)
        {
            return;
        }

        var fieldState = CollectionField.Classify(visit, index, field);

        // A flush that refuses the field cannot settle it. Check before the clean fast path,
        // and never reinterpret another owner's snapshot as this owner's orphans.
        if (fieldState == CollectionFieldState.Refused)
        {
            HasWrites = true;

            return;
        }

        if (fieldState == CollectionFieldState.Untouched)
        {
            return;
        }

        // A changed collection of a read-only owner: the flush refuses it, and IsDirty answers that
        // something is pending without throwing (ADR-0032, Decision 4; ADR-0025, item 6).
        if (visit.Mode == CascadeMode.ReadOnly)
        {
            HasWrites = true;

            return;
        }

        var loader = visit.Loaders.Collection<TChild>(index);

        // A membership change of a loaded, versioned owner writes its version (ADR-0024): the same
        // query the write pass records the owner with, so a collection edit that adds or removes no row
        // of its own is still a pending write. The tracker knows whether the owner has a version.
        _membershipChanged |= OwnerVersionChange.IsDue(visit.Mode, loader, field);

        var members = field is PersistentBag<TChild> own ? own.Members : field;
        var tracker = trackers.ExistingMembersOf<TChild>();
        var persists = (loader.Cascade & Cascade.Persist) != 0;

        if (members is not null)
        {
            var modified = field is not PersistentBag<TChild> { Modified: false };
            var links = loader.OwnedKey is null ? null : trackers.ExistingOwnerLinksOf<TChild>();
            var unadmitted = CollectionMembership.BagOfUnadmittedMembers(
                visit.Mode,
                persists,
                field
            );

            foreach (var member in members)
            {
                if (
                    RefusesMember(
                        visit,
                        modified,
                        persists,
                        unadmitted,
                        member,
                        ownerId,
                        backReference,
                        tracker,
                        links
                    )
                )
                {
                    HasWrites = true;

                    return;
                }
            }
        }

        if (field is PersistentBag<TChild> { Modified: false })
        {
            return;
        }

        if (persists)
        {
            var candidates = new NewMemberCandidates<TChild>(
                members,
                tracker,
                field as PersistentBag<TChild>
            );

            if (candidates.Next() is not null)
            {
                HasWrites = true;

                return;
            }
        }

        if (
            loader.KeepsSnapshot
            && tracker is not null
            && field is PersistentBag<TChild> bag
            && !bag.Snapshot().IsEmpty
        )
        {
            var orphans = new OrphanCandidates<TChild>(bag, tracker);

            HasWrites = orphans.Next() is not null;
        }
    }

    public void VisitManyToMany<TTarget>(
        in CollectionCascade visit,
        int index,
        ref IList<TTarget> field
    )
        where TTarget : class
    {
        // A deleted owner is pending already, and its join rows go with it.
        if (HasWrites || visit.Mode is CascadeMode.Removed or CascadeMode.Forgotten)
        {
            return;
        }

        var bag = field as PersistentBag<TTarget>;

        if (bag is not null && !ReferenceEquals(bag.Owner, visit.Owner))
        {
            HasWrites = true;

            return;
        }

        var own = bag is { IsDetached: false } && visit.Loaders.HoldsManyToMany(index, bag.Loader);

        if (visit.Mode == CascadeMode.ReadOnly)
        {
            HasWrites = !own || bag!.Modified;

            return;
        }

        if (own && !bag!.Modified)
        {
            return;
        }

        var loader = visit.Loaders.ManyToMany<TTarget>(index);

        var members = own ? bag!.Members : field;
        var tracker = trackers.ExistingMembersOf<TTarget>();
        var persists = (loader.Cascade & Cascade.Persist) != 0;

        if (members is not null)
        {
            foreach (var member in members)
            {
                // The flush refuses a null member of the side that writes.
                if (
                    loader.WritesJoin
                    && (member is null || tracker?.StandingOf(member) == EntityStanding.Removed)
                )
                {
                    HasWrites = true;

                    return;
                }
            }
        }

        if (
            persists
            && new NewMemberCandidates<TTarget>(members, tracker, own ? bag : null).Next()
                is not null
        )
        {
            HasWrites = true;

            return;
        }

        if (!loader.WritesJoin)
        {
            return;
        }

        _membershipChanged |= OwnerVersionChange.IsDue(visit.Mode, loader, field);

        // A list the flush has not adopted yet is one it writes, unless a new owner holds nothing.
        // Nothing is created here: the walk over the trackers must not add one.
        HasWrites = own
            ? loader.CreatedJoin?.HasChanges(bag!, ownerIsAdded: visit.Mode == CascadeMode.Added)
                ?? true
            : visit.Mode != CascadeMode.Added || field is { Count: > 0 };
    }

    public void VisitElement<TElement, TOwnerId>(
        in CollectionCascade visit,
        int index,
        ref IList<TElement> field,
        TOwnerId ownerId
    )
        where TOwnerId : notnull, IEquatable<TOwnerId>
    {
        if (HasWrites)
        {
            return;
        }

        if (
            field is PersistentElementBag<TElement> shared
            && PersistentElementBag<TElement>.IsShared(shared, visit.Owner)
        )
        {
            HasWrites = true;

            return;
        }

        if (visit.Loaders is not IElementCollectionLoaders elementLoaders)
        {
            throw new InvalidOperationException(
                $"The association loaders for '{visit.Owner.GetType().FullName}' do not support element collections."
            );
        }

        var isOwnCleanBag =
            field is PersistentElementBag<TElement> { Modified: false, IsDetached: false } clean
            && elementLoaders.HoldsElement(index, clean.Loader);

        if (visit.Mode == CascadeMode.ReadOnly)
        {
            if (!isOwnCleanBag)
            {
                HasWrites = true;
            }

            return;
        }

        if (isOwnCleanBag)
        {
            return;
        }

        var loader = elementLoaders.ElementCollection<TElement>(index);

        _membershipChanged |= OwnerVersionChange.IsElementDue(visit.Mode, loader, field);

        if (
            field is not PersistentElementBag<TElement> bag
            || bag.IsDetached
            || !elementLoaders.HoldsElement(index, bag.Loader)
        )
        {
            HasWrites = true;

            return;
        }

        if (
            (visit.Mode == CascadeMode.Loaded && bag.StoredRows != StoredRowsState.Empty)
            || bag.LoadedCount > 0
        )
        {
            HasWrites = true;
        }
    }

    private bool RefusesMember<TChild, TOwnerId>(
        in CollectionCascade visit,
        bool modified,
        bool persists,
        PersistentBag<TChild>? unadmitted,
        TChild member,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference,
        ICascadeMembers<TChild>? tracker,
        IOwnerLinks<TChild>? links
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        !CollectionMembership.IsNeverWritten(unadmitted, member, tracker)
            && CollectionMembership.RefusesTenantMember(member, modified && persists, trackers)
        || CollectionMembership.RefusesBackReference(modified, member, ownerId, backReference)
        || modified
            && persists
            && CollectionMembership.RefusesRemovedMember(
                tracker?.StandingOf(member) ?? EntityStanding.Untracked
            )
        || CollectionMembership.RefusesOwnerMember(modified, member, visit.Owner, tracker, links);
}
