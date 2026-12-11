using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Reads the key of an owner's reference when it holds only the key (ADR-0022, Decision 4): generated
/// code passes a <see langword="static"/> method over its accessor, so no delegate is allocated per call.
/// </summary>
/// <typeparam name="TEntity">The entity that owns the reference.</typeparam>
/// <typeparam name="TId">The identifier type of the target.</typeparam>
/// <param name="entity">The owner.</param>
/// <param name="key">The key, when the reference holds only the key.</param>
/// <returns><see langword="true"/> when the reference holds only the key; no target, or a loaded one, is <see langword="false"/>.</returns>
public delegate bool ReadReferenceKey<in TEntity, TId>(
    TEntity entity,
    [MaybeNullWhen(false)] out TId key
);
