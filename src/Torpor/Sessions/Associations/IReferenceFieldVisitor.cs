using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// A typed port for what needs the identifier type of a reference (ADR-0022, Decision 4): the field
/// closes it through one generic hop, so descriptors stay free of the identifier and of loading.
/// </summary>
/// <typeparam name="TResult">What the visit produces.</typeparam>
internal interface IReferenceFieldVisitor<out TResult>
{
    TResult Visit<TEntity, TTarget, TId>(ReferenceField<TEntity, TTarget, TId> field)
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId>;
}
