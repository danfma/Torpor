using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>Creates the typed fetch of a descriptor for one query call.</summary>
internal sealed class AssociationFetch<TEntity>(AssociationLoadScope scope)
    : IAssociationVisitor<TEntity, FetchedAssociation>
    where TEntity : class
{
    public FetchedAssociation OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => scope.Loaders.Fetch<TChild>(association.Index);

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        association.FieldOf(scope.Associations).Accept(new ReferenceFetches(scope));
}
