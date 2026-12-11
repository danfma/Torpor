using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Closes the identifier type of a reference (ADR-0022, Decision 4): the one generic hop from the
/// descriptor to <see cref="ReferenceFetch{TEntity, TTarget, TId}"/>, a generic virtual call on an
/// object generated code created with closed types, which Native AOT compiles ahead of time. The
/// catalog checked at build that the field belongs to the entity and target of its edge.
/// </summary>
internal sealed class ReferenceFetches(AssociationLoadScope scope, ReadMode mode)
    : IReferenceFieldVisitor<FetchedAssociation>
{
    public FetchedAssociation Visit<TEntity, TTarget, TId>(
        ReferenceField<TEntity, TTarget, TId> field
    )
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId> =>
        new ReferenceFetch<TEntity, TTarget, TId>(field, scope, mode);
}
