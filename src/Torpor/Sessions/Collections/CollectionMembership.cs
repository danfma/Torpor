using System;

namespace Torpor.Sessions.Collections;

/// <summary>Pure membership refusals; only execution produces their diagnostics or changes links.</summary>
internal static class CollectionMembership
{
    public static bool PointsBack<TOwnerId>(BackReference<TOwnerId> reference, TOwnerId ownerId)
        where TOwnerId : notnull, IEquatable<TOwnerId> => reference.Names(ownerId);

    public static bool IsAnotherOwner(object? linked, object owner) =>
        linked is not null && !ReferenceEquals(linked, owner);

    public static bool IsUnseen<TChild>(TChild child, IOwnerLinks<TChild> links)
        where TChild : class => links.WasDeletedUnseen(child);

    public static bool IsUnseen<TChild>(
        TChild child,
        EntityStanding standing,
        IOwnerLinks<TChild> links
    )
        where TChild : class => standing == EntityStanding.New && IsUnseen(child, links);

    public static bool HasUnknownOwner(EntityStanding standing, object? linked) =>
        standing == EntityStanding.Loaded && linked is null;

    public static bool RefusesOwner<TChild>(
        TChild child,
        object owner,
        EntityStanding standing,
        IOwnerLinks<TChild> links,
        object? linked
    )
        where TChild : class =>
        standing is not (EntityStanding.Untracked or EntityStanding.Removed)
        && (
            IsUnseen(child, standing, links)
            || HasUnknownOwner(standing, linked)
            || IsAnotherOwner(linked, owner)
        );

    /// <summary>Composes when each member refusal applies, shared by inspection and execution guards.</summary>
    public static bool RefusesMember(
        bool modified,
        bool persists,
        EntityStanding standing,
        bool refusesTenant = false,
        bool pointsBack = true,
        bool refusesOwner = false,
        bool ownerStays = true,
        CollectionMemberRefusal checks = CollectionMemberRefusal.All
    ) =>
        (checks & CollectionMemberRefusal.Tenant) != 0
            && refusesTenant
            && !(ownerStays && modified && persists && standing == EntityStanding.Untracked)
        || ownerStays
            && modified
            && (
                (checks & CollectionMemberRefusal.BackReference) != 0 && !pointsBack
                || (checks & CollectionMemberRefusal.Removed) != 0
                    && persists
                    && standing == EntityStanding.Removed
            )
        || (checks & CollectionMemberRefusal.Owner) != 0
            && (modified || !ownerStays)
            && refusesOwner;

    public static bool RefusesTenant<TChild>(TChild child, ICascadeMembers<TChild>? tracker)
        where TChild : class =>
        tracker is { RequiresMembershipVerification: true } && !tracker.HasValidMembership(child);
}
