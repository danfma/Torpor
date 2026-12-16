using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Builds a stateless criteria fetch for each association descriptor (ADR-0033, Decision 5):
/// many-to-one references produce a <see cref="StatelessReferenceFetch{TEntity, TTarget, TId}"/>,
/// while collections are already refused by <see cref="StatelessCriteria{TEntity}.Fetch"/>.
/// </summary>
internal sealed class StatelessAssociationFetch<TEntity>(
    UntrackedEntities<TEntity> reader,
    StatelessReferenceTargets targets,
    StatelessReaders readers,
    TenantIdentifier? tenant
) : IAssociationVisitor<TEntity, FetchedAssociation>
    where TEntity : class
{
    public FetchedAssociation OneToMany<TChild>(OneToManyAssociation<TEntity, TChild> association)
        where TChild : class => throw RefuseCollection(association.Name);

    public FetchedAssociation ManyToOne<TTarget>(ManyToOneAssociation<TEntity, TTarget> association)
        where TTarget : class =>
        association
            .FieldOf(reader.Loaders.Associations)
            .Accept(new StatelessReferenceFetches(targets, readers, tenant));

    /// <summary>The Decision 9 refusal thrown when a stateless criteria asks to fetch a collection.</summary>
    internal static InvalidOperationException RefuseCollection(string collection) =>
        new(
            $"A stateless session does not fetch collections: '{typeof(TEntity).Name}.{collection}'. Fetch references only, and read the children with a query of their own."
        );
}
