using System;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Locking;

/// <summary>
/// Which entities a lock can act on (ADR-0020, Decision 4): the one classification of an instance
/// by its standing in the session, shared by every lock that takes an instance. Each caller gives
/// the advice that suits its mode, so a refusal never points at a call its mode would also refuse.
/// </summary>
internal static class LockTargets
{
    /// <summary>The advice for <c>Upgrade</c>, <c>UpgradeNoWait</c> and <c>UpgradeNoKey</c>: a locked <c>Get</c> tracks the entity.</summary>
    public const string UpgradeAdvice = "Get it in this session, with the lock mode, instead.";

    /// <summary>The advice for <c>Force</c>, whose <c>Get</c> refuses an entity the session does not track.</summary>
    public const string ForceAdvice =
        "Get it in this session with LockMode.Upgrade, then Lock(entity, LockMode.Force).";

    /// <summary>
    /// Tells whether an instance is a loaded entity, and finds its entry. Locking a loaded one sends
    /// a statement; locking one added and not flushed does not, because its row does not exist yet and
    /// its <c>INSERT</c> will hold the row's lock until the transaction ends.
    /// </summary>
    /// <param name="tracker">The session's tracker of the entity.</param>
    /// <param name="entity">The instance.</param>
    /// <param name="advice">What to do instead, in the words of the mode that refuses.</param>
    /// <param name="index">The entry; meaningful when the instance is loaded.</param>
    /// <returns><see langword="true"/> for a loaded entity, <see langword="false"/> for a new one.</returns>
    /// <exception cref="InvalidOperationException">The instance is not tracked by this session, or is marked for deletion.</exception>
    public static bool IsLoaded<TEntity>(
        EntityTracker<TEntity> tracker,
        TEntity entity,
        string advice,
        out int index
    )
        where TEntity : class =>
        tracker.EntryOf(entity, out index) switch
        {
            EntityStanding.Loaded => true,
            EntityStanding.New => false,
            _ => throw new InvalidOperationException(
                $"Lock reattaches nothing: the entity is not tracked by this session, or is marked for deletion. {advice}"
            ),
        };
}
