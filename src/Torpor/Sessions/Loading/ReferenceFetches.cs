using System;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Closes the identifier type of a reference for a query's fetch (ADR-0022, Decision 4): the same
/// one generic hop as <see cref="ReferenceInitializers{TOwner, TWanted}"/>, to a
/// <see cref="ReferenceFetch{TEntity, TTarget, TId}"/>.
/// </summary>
internal sealed class ReferenceFetches<TOwner, TWanted>(InitializationScope scope)
    : IReferenceFieldVisitor<FetchedAssociation>
    where TOwner : class
    where TWanted : class
{
    public FetchedAssociation Visit<TEntity, TTarget, TId>(
        ReferenceField<TEntity, TTarget, TId> field
    )
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        ReferenceFieldGuard.EnsureOf<TEntity, TTarget, TOwner, TWanted>();

        return new ReferenceFetch<TEntity, TTarget, TId>(field, scope);
    }
}
