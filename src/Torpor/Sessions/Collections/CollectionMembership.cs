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

    public static bool RefusesTenantMember<TChild>(
        TChild child,
        bool admits,
        ICascadeTrackers trackers
    )
        where TChild : class =>
        trackers.RefusesTenant(child)
        && !(
            admits
            && (trackers.ExistingMembersOf<TChild>()?.StandingOf(child) ?? EntityStanding.Untracked)
                == EntityStanding.Untracked
        );

    public static bool RefusesBackReference<TChild, TOwnerId>(
        bool modified,
        TChild child,
        TOwnerId ownerId,
        Func<TChild, BackReference<TOwnerId>>? backReference
    )
        where TChild : class
        where TOwnerId : notnull, IEquatable<TOwnerId> =>
        modified && backReference is not null && !PointsBack(backReference(child), ownerId);

    public static bool RefusesRemovedMember(bool modified, EntityStanding standing) =>
        modified && standing == EntityStanding.Removed;

    public static bool RefusesOwnerMember<TChild>(
        bool checksOwner,
        TChild child,
        object owner,
        ICascadeMembers<TChild>? tracker,
        IOwnerLinks<TChild>? links
    )
        where TChild : class =>
        checksOwner
        && tracker is not null
        && links is not null
        && RefusesOwner(child, owner, tracker.StandingOf(child), links, links.OwnerOf(child));

    public static bool RefusesTenant<TChild>(TChild child, ICascadeMembers<TChild>? tracker)
        where TChild : class =>
        tracker is { RequiresMembershipVerification: true } && !tracker.HasValidMembership(child);
}
