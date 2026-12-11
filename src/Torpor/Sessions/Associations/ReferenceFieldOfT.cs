using System;

namespace Torpor.Sessions.Associations;

/// <summary>The field of a reference of <typeparamref name="TEntity"/> to <typeparamref name="TTarget"/>; see <see cref="ReferenceField"/>.</summary>
/// <typeparam name="TEntity">The entity that owns the reference.</typeparam>
/// <typeparam name="TTarget">The target entity.</typeparam>
/// <typeparam name="TId">The identifier type of the target.</typeparam>
internal sealed class ReferenceField<TEntity, TTarget, TId>(
    ReadReferenceKey<TEntity, TId> read,
    WriteReferenceTarget<TEntity, TTarget> write
) : ReferenceField
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    internal override Type EntityType => typeof(TEntity);

    internal override Type TargetType => typeof(TTarget);

    internal override Type IdType => typeof(TId);

    /// <summary>Reads the key of the owner's reference when it holds only the key.</summary>
    public bool TryReadKey(TEntity owner, out TId key)
    {
        if (read(owner, out var found))
        {
            key = found;

            return true;
        }

        key = default!;

        return false;
    }

    /// <summary>Writes the loaded target into the owner's reference.</summary>
    public void Write(TEntity owner, TTarget target) => write(owner, target);

    internal override TResult Accept<TResult>(IReferenceFieldVisitor<TResult> visitor) =>
        visitor.Visit(this);
}
