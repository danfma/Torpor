namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of the session's trackers: which of them own collections, and the members of a child type.</summary>
internal interface ICascadeTrackers
{
    /// <summary>Gets whether any tracker owns collections, so a flush needs a cascade pass.</summary>
    bool HasCollectionOwners { get; }

    /// <summary>Finds or creates the tracker of a child entity.</summary>
    /// <typeparam name="TChild">The child entity.</typeparam>
    /// <returns>The tracker's cascade view.</returns>
    ICascadeMembers<TChild> MembersOf<TChild>()
        where TChild : class;

    /// <summary>Refuses a new child of a key-owning collection that no owner's collection holds (ADR-0019), once the pass has linked every member.</summary>
    void VerifyOwnerLinks();

    /// <summary>Runs one round of the pass: every tracker that owns collections visits its entities.</summary>
    /// <param name="pass">The pass the entities hand their collections to.</param>
    void CascadeCollections(CollectionCascadePass pass);
}
