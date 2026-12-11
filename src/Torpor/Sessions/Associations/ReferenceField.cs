using System;
using System.ComponentModel;

namespace Torpor.Sessions.Associations;

/// <summary>
/// The field of a full reference, as generated code hands it to the session (ADR-0022, Decision 4):
/// it reads the key of a key-only reference and writes a loaded target, without reflection. Generated
/// code creates one per reference through <see cref="For{TEntity, TTarget, TId}"/> from static methods
/// over its accessors.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ReferenceField
{
    private protected ReferenceField() { }

    /// <summary>Gets the entity type that owns the reference.</summary>
    internal abstract Type EntityType { get; }

    /// <summary>Gets the target type.</summary>
    internal abstract Type TargetType { get; }

    /// <summary>Gets the identifier type of the target, which the catalog checks against the target's own.</summary>
    internal abstract Type IdType { get; }

    /// <summary>The one generic hop that closes the identifier type for the code that needs it.</summary>
    internal abstract TResult Accept<TResult>(IReferenceFieldVisitor<TResult> visitor);

    /// <summary>Creates the field of one reference.</summary>
    /// <typeparam name="TEntity">The entity that owns the reference.</typeparam>
    /// <typeparam name="TTarget">The target entity.</typeparam>
    /// <typeparam name="TId">The identifier type of the target.</typeparam>
    /// <param name="read">Reads the key of a key-only reference.</param>
    /// <param name="write">Writes a loaded target.</param>
    /// <returns>The field.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static ReferenceField For<TEntity, TTarget, TId>(
        ReadReferenceKey<TEntity, TId> read,
        WriteReferenceTarget<TEntity, TTarget> write
    )
        where TEntity : class
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);

        return new ReferenceField<TEntity, TTarget, TId>(read, write);
    }
}
