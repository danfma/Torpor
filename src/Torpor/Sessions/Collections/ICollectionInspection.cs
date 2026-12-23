namespace Torpor.Sessions.Collections;

/// <summary>
/// A collection visitor that only inspects (the dirty check): it learns, owner by owner, whether a
/// membership change would write the owner's version (ADR-0024), which the write pass instead records
/// by itself. The tracker, which knows whether its type has a version, tells it.
/// </summary>
internal interface ICollectionInspection : ICollectionVisitor
{
    /// <summary>
    /// Ends the visit of one owner: if a collection of it changed membership in a way that increments the
    /// owner's version, and the owner has one, the inspection has found a write. Forgets the change either way.
    /// </summary>
    /// <param name="ownerIsVersioned">Whether the owner's entity type has a version.</param>
    void CountOwnerVersionWrite(bool ownerIsVersioned);

    /// <summary>Records a collection the flush would refuse, which counts as a pending write (ADR-0025, item 6).</summary>
    void CountRefusal();
}
