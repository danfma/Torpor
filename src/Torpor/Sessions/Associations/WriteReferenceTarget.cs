namespace Torpor.Sessions.Associations;

/// <summary>Writes a loaded target into an owner's reference field (ADR-0022, Decision 4).</summary>
/// <typeparam name="TEntity">The entity that owns the reference.</typeparam>
/// <typeparam name="TTarget">The target entity.</typeparam>
/// <param name="entity">The owner.</param>
/// <param name="target">The loaded target.</param>
public delegate void WriteReferenceTarget<in TEntity, in TTarget>(TEntity entity, TTarget target);
