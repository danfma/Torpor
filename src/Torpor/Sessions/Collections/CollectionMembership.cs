using System;
using System.Collections.Generic;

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

    /// <summary>
    /// Gets the bag whose unwritten members the cascade of a visit leaves alone (ADR-0032, Decision 5):
    /// the bag of an owner that stays, when the collection cascades Persist and the bag holds any.
    /// Reading it costs one integer test per bag.
    /// </summary>
    /// <param name="mode">How the owner stands.</param>
    /// <param name="persists">Whether the collection cascades Persist.</param>
    /// <param name="field">The collection field.</param>
    /// <returns>The bag; <see langword="null"/> when there is none to look through.</returns>
    public static PersistentBag<TChild>? BagOfUnadmittedMembers<TChild>(
        CascadeMode mode,
        bool persists,
        IList<TChild> field
    )
        where TChild : class =>
        persists
        && mode is CascadeMode.Added or CascadeMode.Loaded
        && field is PersistentBag<TChild> { HoldsUnwritten: true } bag
            ? bag
            : null;

    /// <summary>
    /// Tells whether a member is one that no row holds and nothing admits or writes: an unwritten
    /// member of the bag that the session does not track. Nothing verifies it; the application
    /// that adds it to the session brings it under the checks of a tracked member.
    /// </summary>
    /// <param name="bag">The bag of <see cref="BagOfUnadmittedMembers{TChild}"/>.</param>
    /// <param name="member">A member of the bag.</param>
    /// <param name="tracker">The session's tracker of the members, if it has one.</param>
    /// <returns><see langword="true"/> if the member is never written by the cascade.</returns>
    public static bool IsNeverWritten<TChild>(
        PersistentBag<TChild>? bag,
        TChild member,
        ICascadeMembers<TChild>? tracker
    )
        where TChild : class =>
        bag is not null
        && bag.IsUnwritten(member)
        && (tracker?.StandingOf(member) ?? EntityStanding.Untracked) == EntityStanding.Untracked;

    /// <summary>
    /// Tells whether a queued member of an unloaded bag had a row when queued and was evicted since,
    /// so cascade checks and inspection ignore it until the bag settles or loads.
    /// </summary>
    /// <param name="bag">The bag holding the member, if any.</param>
    /// <param name="member">A member of the bag.</param>
    /// <returns><see langword="true"/> if the member is an evicted queued member with a row.</returns>
    public static bool IsIgnoredEvictedQueueMember<TChild>(
        PersistentBag<TChild>? bag,
        TChild member
    )
        where TChild : class => bag is not null && bag.IsEvictedQueuedWithRow(member);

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

    public static bool RefusesRemovedMember(EntityStanding standing) =>
        standing == EntityStanding.Removed;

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
