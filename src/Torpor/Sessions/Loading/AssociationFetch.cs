using System;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>Creates the typed fetch of a descriptor for one query call.</summary>
internal sealed class AssociationFetch<TEntity>(AssociationLoaders loaders)
    : IAssociationVisitor<TEntity, CollectionFetch>
    where TEntity : class
{
    public CollectionFetch OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => loaders.Fetch<TChild>(association.Index);

    public CollectionFetch ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        throw new NotSupportedException(
            $"Fetching the reference '{association.Name}' with a query is not supported yet (ADR-0022, slice 4): initialize it with ISession.InitializeAsync."
        );
}
