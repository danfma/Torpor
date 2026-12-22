using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Creates the typed fetch of a descriptor for one query call, tracking in the call's mode: a query's
/// own mode, or an implicit one for <c>Initialize</c> and <c>Get(id, association)</c>'s association
/// (ADR-0032, Decision 4).
/// </summary>
internal sealed class AssociationFetch<TEntity>(AssociationLoadScope scope, ReadMode mode)
    : IAssociationVisitor<TEntity, FetchedAssociation>
    where TEntity : class
{
    public FetchedAssociation OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => scope.Loaders.Fetch<TChild>(association.Index, mode);

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        association.FieldOf(scope.Associations).Accept(new ReferenceFetches(scope, mode));

    public FetchedAssociation ManyToMany<TTarget>(
        ManyToManyAssociation<TEntity, TTarget> association
    )
        where TTarget : class => throw ManyToManyNotSupported.Of(typeof(TEntity), association.Name);

    public FetchedAssociation ElementCollection<TElement>(
        ElementCollectionAssociation<TEntity, TElement> association
    ) => scope.Loaders.FetchElement<TElement>(association.Index);
}
