using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The stateless loader of a many-to-many collection (ADR-0035): its select joins the join table
/// and binds the owner's tenant, and it links no member back to its owner. It adds no field, so it
/// is as large as the one-to-many loader.
/// </summary>
/// <typeparam name="TTarget">The member entity.</typeparam>
internal sealed class StatelessJoinCollectionLoader<TTarget>(
    Type ownerType,
    EntityAssociations associations,
    CollectionSupport support,
    int slot,
    ManyToManyEdge edge
)
    : StatelessCollectionLoader<TTarget>(
        ownerType,
        associations,
        support,
        slot,
        edge.Collection,
        edge.Cascade,
        edge.OptimisticLock
    )
    where TTarget : class
{
    internal override ICollectionScopeBinder? Scope =>
        new OwnerTenantScope(
            Support.OwnerTenant,
            Support.JoinFilters[Associations.JoinIndexOf(Slot)]
        );

    internal override void LinkLoaded(IList<TTarget> members, object owner) { }

    private protected override (CollectionFieldReader Field, KeyColumns ReadKey) FieldAndReadKey()
    {
        var join = Associations.JoinIndexOf(Slot);

        return (Associations.ManyToMany[join].Field, Support.JoinReadKeys[join]);
    }
}
