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

    /// <summary>Pure tenant membership verification; never assigns ownership.</summary>
    bool HasValidMembership(TChild entity);

    /// <summary>Verifies an instance's tenant ownership without ever assigning it.</summary>
    /// <param name="entity">The instance.</param>
    /// <param name="operation">The membership operation of <see cref="TenantOperations"/> a refusal names.</param>
    void EnsureMembership(TChild entity, string operation);

    /// <summary>Tracks a new instance, to be inserted at the flush.</summary>
    /// <param name="entity">The instance.</param>
    void Add(TChild entity);

    /// <summary>Marks an instance for deletion.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns><see langword="true"/> when the instance was new and is forgotten, so its own collections still need to cancel their members' inserts.</returns>
    bool Delete(TChild entity);

    /// <summary>Hands the collections of an instance that was new and was forgotten to the pass, to cancel its members' inserts.</summary>
    /// <param name="entity">The forgotten instance.</param>
    /// <param name="pass">The pass.</param>
    void CascadeForgotten(TChild entity, CollectionCascadePass pass);
}
