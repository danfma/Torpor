using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>Creates the typed fetch of a descriptor for one query call.</summary>
internal sealed class AssociationFetch<TEntity>(AssociationLoaders loaders)
    : IAssociationVisitor<TEntity, CollectionFetch>
    where TEntity : class
{
    public CollectionFetch OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => loaders.Fetch<TChild>(association.Index);
}
