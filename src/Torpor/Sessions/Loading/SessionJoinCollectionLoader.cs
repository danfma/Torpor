using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loader of a many-to-many collection (ADR-0035): its select joins the join table and binds
/// the owner's tenant, and its bags are read-only until Torpor writes join tables (Slice 3).
/// </summary>
/// <typeparam name="TTarget">The member entity.</typeparam>
internal sealed class SessionJoinCollectionLoader<TTarget>(
    ICollectionSource source,
    Type ownerType,
    ManyToManyEdge edge,
    CollectionSupport support,
    int index,
    int join,
    ICollectionOwners? owners
) : SessionCollectionLoader<TTarget>(source, ownerType, edge, support, index, join, owners)
    where TTarget : class
{
    private readonly OwnerTenantScope _scope = new(support.OwnerTenant);

    internal override ICollectionScopeBinder? Scope => _scope;

    private protected override string ReadOnlyMessage(object owner) =>
        ManyToManyNotSupported.Message(OwnerType, Collection);
}
