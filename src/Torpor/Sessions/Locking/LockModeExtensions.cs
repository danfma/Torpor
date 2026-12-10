using System;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Locking;

/// <summary>
/// The one place a <see cref="LockMode"/> becomes its lock node (ADR-0020, Decision 6): the entry
/// points call it first, and from there on the session and the criteria hold a
/// <see cref="SqlRowLock"/>, never a mode, so nothing else can map a mode differently.
/// </summary>
internal static class LockModeExtensions
{
    /// <summary>Gets the lock node of a mode.</summary>
    /// <param name="lockMode">The mode.</param>
    /// <returns>The node; <see langword="null"/> for <see cref="LockMode.None"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="lockMode"/> is not a defined value, or is <see cref="LockMode.Force"/>: it
    /// writes the version and takes no lock clause, so it has no node and never reaches a dialect.
    /// The session handles it before asking for a node; a criteria has no use for it.
    /// </exception>
    public static SqlRowLock? RowLock(this LockMode lockMode) =>
        lockMode switch
        {
            LockMode.None => null,
            LockMode.Upgrade => UpdateLock.Create(),
            LockMode.UpgradeNoWait => UpdateLockNoWait.Create(),
            LockMode.UpgradeNoKey => NoKeyUpdateLock.Create(),
            LockMode.Force => throw new ArgumentOutOfRangeException(
                nameof(lockMode),
                lockMode,
                "LockMode.Force increments the version of an entity the session already loaded: it applies to Lock and to Get of a tracked entity, not to a query."
            ),
            _ => throw new ArgumentOutOfRangeException(
                nameof(lockMode),
                lockMode,
                "Unknown lock mode."
            ),
        };
}
