using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Builds a stateless criteria fetch for each association descriptor (ADR-0033, Decision 5):
/// many-to-one references produce a <see cref="StatelessReferenceFetch{TEntity, TTarget, TId}"/>,
/// and collections produce a <see cref="StatelessCollectionFetch{TChild}"/> that fills each bag
/// read-only.
/// </summary>
internal sealed class StatelessAssociationFetch<TEntity>(
    IQueryOrigin origin,
    UntrackedEntities<TEntity> reader,
    IParameterBinder binder,
    StatelessReferenceTargets targets,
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
        var childReader = readers.For<TChild>();
        var (loader, edge, selects) = reader.Loaders.StatelessFetch<TChild>(association.Index);

        return new StatelessCollectionFetch<TChild>(
            origin,
            binder,
            childReader,
            loader,
            edge,
            selects
        );
    }

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        association
            .FieldOf(reader.Loaders.Associations)
            .Accept(new StatelessReferenceFetches(targets, readers, tenant));
}
