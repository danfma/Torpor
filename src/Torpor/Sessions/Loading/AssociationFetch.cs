using System;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>Creates the typed fetch of a descriptor for one query call.</summary>
internal sealed class AssociationFetch<TEntity>(InitializationScope scope)
    : IAssociationVisitor<TEntity, FetchedAssociation>
    where TEntity : class
{
    public FetchedAssociation OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => scope.Loaders.Fetch<TChild>(association.Index);

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        (
            scope.Associations.ManyToOne[association.Index].Field
            ?? throw new InvalidOperationException(
                $"The association '{association.Name}' holds only the key, so there is no target to fetch."
            )
        ).Accept(new ReferenceFetches<TEntity, TTarget>(scope));
}
