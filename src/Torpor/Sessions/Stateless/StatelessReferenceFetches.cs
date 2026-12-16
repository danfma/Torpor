using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions.Stateless;

/// <summary>Closes the identifier type of a stateless reference fetch without reflection.</summary>
internal sealed class StatelessReferenceFetches(
    StatelessReferenceTargets targets,
    StatelessReaders readers,
    TenantIdentifier? tenant
) : IReferenceFieldVisitor<FetchedAssociation>
{
    public FetchedAssociation Visit<TEntity, TTarget, TId>(
        ReferenceField<TEntity, TTarget, TId> field
    )
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId> =>
        new StatelessReferenceFetch<TEntity, TTarget, TId>(
            field,
            targets,
            readers.For<TTarget, TId>(),
            tenant
        );
}
