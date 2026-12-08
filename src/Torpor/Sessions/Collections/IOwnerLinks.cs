using System;

namespace Torpor.Sessions.Collections;

/// <summary>
/// What a key-owning collection (ADR-0019) needs of its child type's tracker: to know which owner a
/// tracked child belongs to, and to link it to one. Exposed for the children of such a collection only.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal interface IOwnerLinks<in TChild>
    where TChild : class
{
    /// <summary>Gets the owner a tracked child is linked to.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>The owner, or <see langword="null"/> when the tracker knows none (or does not track the instance).</returns>
    object? OwnerOf(TChild entity);

    /// <summary>Reads the identifier of an instance, for the refusals.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>The identifier.</returns>
    object IdentifierOf(TChild entity);

    /// <summary>Tells whether a tracked instance was deleted by identifier without being loaded, and added again: its row may exist, with an owner nobody verified.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns><see langword="true"/> when the instance is tracked and was an unseen delete.</returns>
    bool WasDeletedUnseen(TChild entity);

    /// <summary>
    /// Links a tracked instance to the owner of the collection it belongs to: its <c>INSERT</c> binds
    /// the owner's key through <paramref name="key"/>. An instance the tracker does not hold is ignored.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <param name="owner">The owner of the collection.</param>
    /// <param name="key">Binds the owner's key.</param>
    /// <param name="linked">The owner the instance is linked to already, when that is not <paramref name="owner"/>: a child never changes its owner.</param>
    /// <returns><see langword="false"/> when the instance belongs to another owner, and nothing was changed.</returns>
    bool TryLinkOwner(TChild entity, object owner, ICollectionOwnerKey key, out object? linked);
}
