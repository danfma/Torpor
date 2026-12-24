using System;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The verification of the tenant of the entries a flush writes (ADR-0013), with the flush's cursor,
/// so an entry is verified once though cascade rounds admit more.
/// </summary>
/// <remarks>A field of its tracker: it must stay a mutable field, never a copy.</remarks>
internal struct OwnershipScan<TEntity, TId, TSnapshot, TOwnership>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    private int _verifiedEntries;

    /// <summary>Forgets what was verified: a new flush begins, or the entries moved.</summary>
    public void Restart() => _verifiedEntries = 0;

    /// <summary>Verifies the entries from the cursor up to the given count, advancing it.</summary>
    public void VerifyThrough(
        int count,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        TOwnership ownership
    )
    {
        if (!ownership.HasTenantPredicate)
        {
            return;
        }

        for (; _verifiedEntries < count; _verifiedEntries++)
        {
            if (RefusesAt(_verifiedEntries, entries, ownership))
            {
                ownership.Ensure(
                    entries.EntityAt(_verifiedEntries),
                    TenantAssignment.Verify,
                    TenantOperations.Flush
                );
            }
        }
    }

    /// <summary>Tells whether any entry would be refused, without advancing the cursor.</summary>
    public static bool Refuses(
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        TOwnership ownership
    )
    {
        if (!ownership.HasTenantPredicate)
        {
            return false;
        }

        for (var index = 0; index < entries.Count; index++)
        {
            if (RefusesAt(index, entries, ownership))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Tells whether the scan refuses an entry: one that will be written and whose tenant is not the
    /// session's. A read-only loaded entry writes nothing, so it is skipped (ADR-0032, Decision 2).
    /// </summary>
    private static bool RefusesAt(
        int index,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        TOwnership ownership
    ) =>
        entries.StateAt(index) switch
        {
            EntryState.New or EntryState.Removed => true,
            EntryState.Loaded => entries.ReadOnlyCount == 0 || !entries.IsReadOnly(index),
            _ => false,
        } && !ownership.IsOwned(entries.EntityAt(index));
}
