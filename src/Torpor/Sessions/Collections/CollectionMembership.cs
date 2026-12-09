using System;

namespace Torpor.Sessions.Collections;

/// <summary>Pure membership refusals; only execution produces their diagnostics or changes links.</summary>
internal static class CollectionMembership
{
    public static bool PointsBack<TOwnerId>(BackReference<TOwnerId> reference, TOwnerId ownerId)
        where TOwnerId : notnull, IEquatable<TOwnerId> => reference.Names(ownerId);

    public static bool IsAnotherOwner(object? linked, object owner) =>
        linked is not null && !ReferenceEquals(linked, owner);

    public static bool IsUnseen<TChild>(
        TChild child,
        EntityStanding standing,
        IOwnerLinks<TChild> links
    )
        where TChild : class => standing == EntityStanding.New && links.WasDeletedUnseen(child);

    public static bool HasUnknownOwner(EntityStanding standing, object? linked) =>
        standing == EntityStanding.Loaded && linked is null;

    public static bool RefusesOwner<TChild>(
        TChild child,
        object owner,
        EntityStanding standing,
        IOwnerLinks<TChild> links
    )
        where TChild : class =>
        standing is not (EntityStanding.Untracked or EntityStanding.Removed)
        && (
            IsUnseen(child, standing, links)
            || HasUnknownOwner(standing, links.OwnerOf(child))
            || IsAnotherOwner(links.OwnerOf(child), owner)
        );

    public static bool RefusesTenant<TChild>(TChild child, ICascadeMembers<TChild>? tracker)
        where TChild : class =>
        tracker is { RequiresMembershipVerification: true } && !tracker.HasValidMembership(child);
}
