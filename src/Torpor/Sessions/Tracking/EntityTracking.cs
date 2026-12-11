namespace Torpor.Sessions.Tracking;

/// <summary>
/// How a read call tracks the entities it loads (ADR-0032, Decision 3): with a snapshot that every
/// flush compares, or read-only, with none. Untracked reads are not a mode of the tracker: they
/// append nothing (ADR-0033's rows seam).
/// </summary>
internal enum EntityTracking : byte
{
    /// <summary>The entry keeps a snapshot, so a flush writes what changed.</summary>
    Writable,

    /// <summary>The entry keeps no snapshot: it is never dirty-checked and never updated.</summary>
    ReadOnly,
}
