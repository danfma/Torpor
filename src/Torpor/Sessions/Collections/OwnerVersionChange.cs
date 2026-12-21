using System.Collections.Generic;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Pure query of ADR-0024's guard: whether the state of one collection field makes the version of its
/// owner due. It lives beside <see cref="NewMemberCandidates{TChild}"/> and
/// <see cref="OrphanCandidates{TChild}"/> and is consumed by both visitors, which hand it the field as
/// it stands: the write pass records the owner with it, and the write inspection answers
/// <c>IsDirty</c> with it, so "the membership changed" is decided in one place, consistently with
/// <see cref="CollectionField"/>.
/// </summary>
internal static class OwnerVersionChange
{
    /// <summary>
    /// Tells whether the collection's membership change increments the owner's version: the owner is
    /// loaded (a new owner's <c>INSERT</c> creates its version, a removed one is deleted), the field
    /// changed (a bag that is modified, a re-added member included, or a plain list that replaced it and
    /// that the pass adopts as modified) and the mapping did not opt out with <c>OptimisticLock(false)</c>.
    /// Whether the owner has a version is the tracker's to say.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="mode">How the owner is visited.</param>
    /// <param name="loader">The collection's loader.</param>
    /// <param name="field">The collection field of the owner, as the visit found it or the pass adopted it.</param>
    /// <returns><see langword="true"/> if the owner's guard is due.</returns>
    public static bool IsDue<TChild>(
        CascadeMode mode,
        CollectionLoader<TChild> loader,
        IList<TChild> field
    )
        where TChild : class =>
        mode == CascadeMode.Loaded
        && loader.OptimisticLock
        && field is not PersistentBag<TChild> { Modified: false };

    /// <summary>
    /// Tells whether a dirty element collection increments its loaded owner's version (ADR-0024,
    /// ADR-0036).
    /// </summary>
    public static bool IsElementDue<TElement>(
        CascadeMode mode,
        ElementCollectionLoader<TElement> loader,
        IList<TElement> field
    ) =>
        mode == CascadeMode.Loaded
        && loader.OptimisticLock
        && field is not PersistentElementBag<TElement> { Modified: false };
}
