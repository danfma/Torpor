namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of one entity type's tracker: where an instance stands, and to add or delete it.</summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal interface ICascadeMembers<in TChild>
    where TChild : class
{
    /// <summary>Tells where an instance stands with the tracker.</summary>
    /// <param name="entity">The instance.</param>
    /// <returns>Untracked, present or removed.</returns>
    EntityStanding StandingOf(TChild entity);

    /// <summary>Tracks a new instance, to be inserted at the flush.</summary>
    /// <param name="entity">The instance.</param>
    void Add(TChild entity);

    /// <summary>Marks an instance for deletion.</summary>
    /// <param name="entity">The instance.</param>
    void Delete(TChild entity);
}
