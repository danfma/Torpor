using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Builds a stateless criteria fetch for each association descriptor (ADR-0033, Decision 5):
/// many-to-one references produce a <see cref="StatelessReferenceFetch{TEntity, TTarget, TId}"/>,
/// and collections produce a <see cref="CollectionFetch{TChild}"/> backed by
/// <see cref="StatelessCollectionSource"/> and <see cref="StatelessCollectionLoader{TChild}"/> so
/// each bag fills read-only.
/// </summary>
internal sealed class StatelessAssociationFetch<TEntity>(
    UntrackedEntities<TEntity> reader,
    StatelessReferenceTargets targets,
    StatelessCollectionSource collections,
    StatelessElementCollectionSource elementCollections,
    StatelessReaders readers,
    TenantIdentifier? tenant
) : IAssociationVisitor<TEntity, FetchedAssociation>
    where TEntity : class
{
    public FetchedAssociation OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class
    {
        // Resolving the child reader before root SQL runs rejects unmapped children and global
        // sessions reading tenant-scoped collections upfront.
        _ = readers.For<TChild>();

        return reader.Loaders.StatelessCollection<TChild>(association.Index).Fetch(collections);
    }

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        association
            .FieldOf(reader.Loaders.Associations)
            .Accept(new StatelessReferenceFetches(targets, readers, tenant));

    public FetchedAssociation ManyToMany<TTarget>(
        ManyToManyAssociation<TEntity, TTarget> association
    )
        where TTarget : class
    {
        _ = readers.For<TTarget>();

        return reader.Loaders.StatelessManyToMany<TTarget>(association.Index).Fetch(collections);
    }

    public FetchedAssociation ElementCollection<TElement>(
        ElementCollectionAssociation<TEntity, TElement> association
    ) =>
        reader
            .Loaders.StatelessElementCollection<TElement>(association.Index)
            .Fetch(elementCollections);
}
