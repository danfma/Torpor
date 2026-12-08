using System;
using Torpor.Sessions.Loading;

namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of one entity type's tracker: where an instance stands, and to add or delete it.</summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal interface ICascadeMembers<in TChild>
    where TChild : class
{
    /// <summary>Gets whether this child tracker enforces column tenant ownership.</summary>
    bool RequiresMembershipVerification { get; }

    /// <summary>Tells where an instance stands with the tracker.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>Untracked, present or removed.</returns>
    EntityStanding StandingOf(TChild entity);

    /// <summary>Verifies an instance's tenant ownership without ever assigning it.</summary>
    /// <param name="entity">The instance.</param>
    /// <param name="operation">The membership operation of <see cref="TenantOperations"/> a refusal names.</param>
    void EnsureMembership(TChild entity, string operation);

    /// <summary>Tracks a new instance, to be inserted at the flush.</summary>
    /// <param name="entity">The instance.</param>
    void Add(TChild entity);

    /// <summary>Gets the owner an instance of a key-owning collection's child is linked to (ADR-0019), if any.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>The owner, or <see langword="null"/> when the tracker knows none.</returns>
    object? OwnerOf(TChild entity);

    /// <summary>Reads the identifier of an instance, for messages.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>The identifier.</returns>
    object IdentifierOf(TChild entity);

    /// <summary>
    /// Links a tracked instance to the owner of the collection it belongs to (ADR-0019): its
    /// <c>INSERT</c> binds the owner's key through <paramref name="key"/>. An instance the tracker does
    /// not hold is ignored.
    /// </summary>
    /// <param name="entity">The instance.</param>
    /// <param name="owner">The owner of the collection.</param>
    /// <param name="key">Binds the owner's key.</param>
    /// <exception cref="InvalidOperationException">The instance is linked to another owner already: a child never changes its owner.</exception>
    void LinkOwner(TChild entity, object owner, ICollectionOwnerKey key);

    /// <summary>Marks an instance for deletion.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns><see langword="true"/> when the instance was new and is forgotten, so its own collections still need to cancel their members' inserts.</returns>
    bool Delete(TChild entity);

    /// <summary>Hands the collections of an instance that was new and was forgotten to the pass, to cancel its members' inserts.</summary>
    /// <param name="entity">The forgotten instance.</param>
    /// <param name="pass">The pass.</param>
    void CascadeForgotten(TChild entity, CollectionCascadePass pass);
}
