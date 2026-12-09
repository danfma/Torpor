using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>Inspects collection writes without loading, attaching, admitting or deleting members.</summary>
internal sealed class CollectionWriteInspection(ICascadeTrackers trackers) : ICollectionVisitor
{
    public bool HasWrites { get; private set; }

    public bool IsComplete => HasWrites;

    // Added is defensive: IsDirty already returns true for every pending new entry's INSERT.
    public bool Visits(CascadeMode mode) => mode is CascadeMode.Loaded or CascadeMode.Added;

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

        var loader = visit.Loaders.Collection<TChild>(index);
        var members = field is PersistentBag<TChild> own ? own.Members : field;
        var tracker = trackers.ExistingMembersOf<TChild>();
        var persists = (loader.Cascade & Cascade.Persist) != 0;

        if (members is not null)
        {
            var modified = field is not PersistentBag<TChild> { Modified: false };
            var links = loader.OwnedKey is null ? null : trackers.ExistingOwnerLinksOf<TChild>();

            foreach (var member in members)
            {
                var standing = tracker?.StandingOf(member) ?? EntityStanding.Untracked;
                var linked = links?.OwnerOf(member);

                if (
                    CollectionMembership.RefusesMember(
                        modified,
                        persists,
                        standing,
                        refusesTenant: tracker is null
                            ? !trackers.HasValidMembership(member)
                            : CollectionMembership.RefusesTenant(member, tracker),
                        pointsBack: backReference is null
                            || CollectionMembership.PointsBack(backReference(member), ownerId),
                        refusesOwner: links is not null
                            && CollectionMembership.RefusesOwner(
                                member,
                                visit.Owner,
                                standing,
                                links,
                                linked
                            )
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

        // ADR-0024's shared membership-change predicate belongs next to OrphanCandidates.
        if (persists)
        {
            var candidates = new NewMemberCandidates<TChild>(members, tracker);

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
}
