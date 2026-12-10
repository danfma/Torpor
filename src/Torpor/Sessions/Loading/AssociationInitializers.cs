using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>Creates the <see cref="AssociationInitializer"/> of a descriptor over validated owners (ADR-0022, Decision 4).</summary>
internal sealed class AssociationInitializers<TEntity>(
    IReadOnlyList<TEntity> owners,
    InitializationScope scope
) : IAssociationVisitor<TEntity, AssociationInitializer>
    where TEntity : class
{
    public AssociationInitializer OneToMany<TChild>(
        OneToManyAssociation<TEntity, TChild> association
    )
        where TChild : class =>
        new CollectionInitializer(scope.Loaders.Fetch<TChild>(association.Index), owners, scope);

    public AssociationInitializer ManyToOne<TTarget>(
        ManyToOneAssociation<TEntity, TTarget> association
    )
        where TTarget : class =>
        (
            scope.Associations.ManyToOne[association.Index].Field
            ?? throw new InvalidOperationException(
                $"The association '{association.Name}' holds only the key, so there is no target to load."
            )
        ).Accept(new ReferenceInitializers<TEntity, TTarget>(owners, scope));
}
