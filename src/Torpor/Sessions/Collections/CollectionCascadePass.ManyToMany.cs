using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Sessions.Joins;

namespace Torpor.Sessions.Collections;

/// <summary>What the pass does with a many-to-many collection (ADR-0035).</summary>
internal sealed partial class CollectionCascadePass
{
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

        var loader = visit.Loaders.ManyToMany<TTarget>(index);

        if (visit.Mode == CascadeMode.Removed)
        {
            PersistentBag<TTarget>.EnsureNotShared(field, visit.Owner, loader);

            // Every link of a deleted owner goes, without loading them; its pairs need no write.
            if (loader.WritesJoin)
            {
                _trackers.EnsureJoins().DeleteByOwner(OwnerOf(visit, loader, index));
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

        if (loader.WritesJoin)
        {
            RecordOwnerWhenVersionDue(visit.Mode, loader, field, visit.Owner);
        }

        // A null member of the side that writes is refused before anything asks the session about it.
        if (loader.WritesJoin && own.Members?.Contains(null!) == true)
        {
            throw OwningJoin<TTarget>.NullMember(own);
        }

        if ((loader.Cascade & Cascade.Persist) != 0)
        {
            Persist(own, loader);
        }
        else if (loader.WritesJoin)
        {
            CheckTargets(own, loader);
        }

        loader.Join?.Collect(own, OwnerOf(visit, loader, index), _trackers.EnsureJoins());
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
}
