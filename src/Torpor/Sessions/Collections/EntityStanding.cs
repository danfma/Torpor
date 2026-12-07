namespace Torpor.Sessions.Collections;

/// <summary>Where an instance stands with its session's tracker, as a collection cascade sees it.</summary>
internal enum EntityStanding
{
    /// <summary>The session does not track this instance (another instance may hold its key).</summary>
    Untracked,

    /// <summary>Tracked as new, not yet inserted: no row exists, so a delete only forgets it.</summary>
    New,

    /// <summary>Tracked as loaded, or inserted by a flush: its row exists and it is not marked for deletion.</summary>
    Loaded,

    /// <summary>Marked for deletion, or being deleted by a flush.</summary>
    Removed,
}
