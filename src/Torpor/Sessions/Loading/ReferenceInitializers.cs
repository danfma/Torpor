using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Closes the identifier type of a reference (ADR-0022, Decision 4): the one generic hop from the
/// descriptor to <see cref="ReferenceInitializer{TEntity, TTarget, TId}"/>, a generic virtual call
/// on an object generated code created with closed types, which Native AOT compiles ahead of time.
/// </summary>
internal sealed class ReferenceInitializers<TOwner, TWanted>(
    IReadOnlyList<TOwner> owners,
    InitializationScope scope
) : IReferenceFieldVisitor<AssociationInitializer>
    where TOwner : class
    where TWanted : class
{
    public AssociationInitializer Visit<TEntity, TTarget, TId>(
        ReferenceField<TEntity, TTarget, TId> field
    )
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        ReferenceFieldGuard.EnsureOf<TEntity, TTarget, TOwner, TWanted>();

        return new ReferenceInitializer<TEntity, TTarget, TId>(
            field,
            (IReadOnlyList<TEntity>)(object)owners,
            scope
        );
    }
}
