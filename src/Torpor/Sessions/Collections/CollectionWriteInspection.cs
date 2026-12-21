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

        var bag = field as PersistentBag<TChild>;
        var members = bag is not null ? bag.Members : field;
        var tracker = trackers.ExistingMembersOf<TChild>();
        var persists = (loader.Cascade & Cascade.Persist) != 0;

        if (members is not null)
        {
            var modified = bag is not { Modified: false };
            var links = loader.OwnedKey is null ? null : trackers.ExistingOwnerLinksOf<TChild>();
            var unadmitted = CollectionMembership.BagOfUnadmittedMembers(
                visit.Mode,
                persists,
                field
            );

            foreach (var member in members)
            {
                if (CollectionMembership.IsIgnoredEvictedQueueMember(bag, member))
                {
                    continue;
                }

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

        if (bag is { Modified: false })
        {
            return;
        }

        if (persists)
        {
            var candidates = new NewMemberCandidates<TChild>(members, tracker, bag);

            if (candidates.Next() is not null)
            {
                HasWrites = true;

                return;
            }
        }

        if (
            loader.KeepsSnapshot
            && tracker is not null
            && bag is not null
            && !bag.Snapshot().IsEmpty
        )
        {
            var orphans = new OrphanCandidates<TChild>(bag, tracker);

            HasWrites = orphans.Next() is not null;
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
