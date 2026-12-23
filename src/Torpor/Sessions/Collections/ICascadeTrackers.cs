using Torpor.Sessions.Joins;

namespace Torpor.Sessions.Collections;

/// <summary>What the cascade pass needs of the session's trackers: which of them own collections, and the members of a child type.</summary>
internal interface ICascadeTrackers
{
    /// <summary>
    /// Gets whether a flush needs a cascade pass: a tracker owns collections, or one is the child of
    /// a key-owning collection and must be linked to its owner.
    /// </summary>
    bool NeedsCascadePass { get; }

    /// <summary>Queries tenant refusal through an existing tracker or the catalog, without creating a tracker.</summary>
    bool RefusesTenant<TChild>(TChild child)
        where TChild : class;

    /// <summary>Finds existing members without creating a tracker.</summary>
    ICascadeMembers<TChild>? ExistingMembersOf<TChild>()
        where TChild : class;

    /// <summary>Finds or creates the tracker of a child entity.</summary>
    /// <typeparam name="TChild">The child entity.</typeparam>
    /// <returns>The tracker's cascade view.</returns>
    ICascadeMembers<TChild> MembersOf<TChild>()
        where TChild : class;

    /// <summary>Finds or creates the tracker of the child of a key-owning collection (ADR-0019), as the port that links it to its owner.</summary>
    /// <typeparam name="TChild">The child entity.</typeparam>
    /// <returns>The tracker's owner links.</returns>
    IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class;

    /// <summary>Reads existing owner links without creating a child tracker.</summary>
    IOwnerLinks<TChild>? ExistingOwnerLinksOf<TChild>()
        where TChild : class;

    /// <summary>Forgets the owner of every new child, which the pass about to run links again.</summary>
    void ResetNewOwnerLinks();

    /// <summary>Refuses a new child of a key-owning collection that no owner's collection holds (ADR-0019), once the pass has linked every member.</summary>
    void VerifyOwnerLinks();

    /// <summary>Visits each collection-owning tracker until the visitor is complete.</summary>
    /// <param name="visitor">The visitor the entities hand their collections to.</param>
    void CascadeCollections(ICollectionVisitor visitor);

    /// <summary>Visits each collection-owning tracker for the dirty check until the inspection is complete (ADR-0024).</summary>
    /// <param name="inspection">The inspection the entities hand their collections to.</param>
    void CascadeCollections(ICollectionInspection inspection);

    /// <summary>Makes due the guard of a loaded, versioned owner whose collection changed (ADR-0024).</summary>
    /// <param name="owner">The owner.</param>
    /// <returns><see langword="true"/> if a tracker has the owner as a loaded entity with a version.</returns>
    bool MarkVersionDue(object owner);

    /// <summary>Runs a write round without inspection's per-entry visitor callbacks.</summary>
    void CascadeCollections(CollectionCascadePass pass) =>
        CascadeCollections((ICollectionVisitor)pass);

    /// <summary>Returns the join writes of the flush (ADR-0035), creating them on first use.</summary>
    IJoinWriteRecorder EnsureJoins();

    /// <summary>Clears the staged writes of element collections and of join rows before a cascade round (ADR-0036, ADR-0035).</summary>
    void ResetElementWrites();

    /// <summary>Settles touched element collection bags and clears the join writes after a successful flush.</summary>
    void AcceptElementWrites();

    /// <summary>Clears the staged writes of element collections and of join rows after a failed flush or clear.</summary>
    void RejectElementWrites();
}
