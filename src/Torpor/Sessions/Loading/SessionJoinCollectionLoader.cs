using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loader of a many-to-many collection (ADR-0035): its select joins the join table and binds
/// the owner's tenant. The bags of the owning side write the join rows; an inverse side writes none.
/// </summary>
/// <typeparam name="TTarget">The member entity.</typeparam>
internal sealed class SessionJoinCollectionLoader<TTarget>(
    ICollectionSource source,
    Type ownerType,
    ManyToManyEdge edge,
    CollectionSupport support,
    int slot,
    int join,
    ICollectionOwners? owners
) : SessionCollectionLoader<TTarget>(source, ownerType, edge, support, slot, join, owners)
    where TTarget : class
{
    private readonly OwnerTenantScope _scope = new(support.OwnerTenant, support.JoinFilters[join]);
    private readonly ICollectionSource _session = source;

    private OwningJoin<TTarget>? _join;

    internal override ICollectionScopeBinder? Scope => _scope;

    internal override OwningJoin<TTarget>? CreatedJoin => _join;

    internal override bool WritesJoin { get; } = !edge.IsInverse;

    internal override bool OwnerHolds(object owner, IList<TTarget> bag) =>
        _session.OwnerHolds(owner, bag);

    // Created on first use: the target's tracker may be this loader's own, for a self-reference.
    internal override OwningJoin<TTarget>? Join =>
        WritesJoin ? _join ??= _session.CreateJoin<TTarget>() : null;
}
