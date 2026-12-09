namespace Torpor.Sessions.Collections;

/// <summary>
/// Pure query of ADR-0024's guard: whether a membership change of one collection makes the
/// version of its owner due. It lives beside <see cref="NewMemberCandidates{TChild}"/> and
/// <see cref="OrphanCandidates{TChild}"/> and is consumed by both visitors: the write pass sets the
/// owner's version-due flag with it, and the write inspection answers <c>IsDirty</c> with it, so the
/// two cannot diverge.
/// </summary>
internal static class OwnerVersionChange
{
    /// <summary>
    /// Tells whether the collection's membership change increments the owner's version: the owner is
    /// loaded and versioned (a new owner's <c>INSERT</c> creates its version, a removed one is
    /// deleted), the collection is modified (any change, a re-added member included) and the mapping
    /// did not opt out with <c>OptimisticLock(false)</c>.
    /// </summary>
    /// <typeparam name="TChild">The member entity.</typeparam>
    /// <param name="visit">How the owner is visited.</param>
    /// <param name="loader">The collection's loader.</param>
    /// <param name="modified">Whether the collection's membership changed since it was loaded or last flushed.</param>
    /// <returns><see langword="true"/> if the owner's guard is due.</returns>
    public static bool IsDue<TChild>(
        in CollectionCascade visit,
        CollectionLoader<TChild> loader,
        bool modified
    )
        where TChild : class =>
        modified
        && loader.OptimisticLock
        && visit is { Mode: CascadeMode.Loaded, OwnerIsVersioned: true };
}
