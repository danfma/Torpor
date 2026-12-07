namespace Torpor.Sessions.Collections;

/// <summary>Where an instance stands with its session's tracker, as a collection cascade sees it.</summary>
internal enum EntityStanding
{
    /// <summary>The session does not track this instance (another instance may hold its key).</summary>
    Untracked,

    /// <summary>Tracked as new or loaded: it will be written, not deleted.</summary>
    Present,

    /// <summary>Marked for deletion, or being deleted by a flush.</summary>
    Removed,
}
