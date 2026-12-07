namespace Torpor.Sessions.Tracking;

/// <summary>Where a tracked entity stands with respect to the database.</summary>
internal enum EntryState : byte
{
    /// <summary>Added to the session and not yet inserted.</summary>
    New = 0,

    /// <summary>Its snapshot matches the row as last read or written.</summary>
    Loaded = 1,

    /// <summary>Inserted by the running flush; becomes loaded when the flush succeeds.</summary>
    Inserting = 2,

    /// <summary>Updated by the running flush; becomes loaded when the flush succeeds.</summary>
    Updating = 3,

    /// <summary>
    /// Marked for deletion by <c>Delete</c>, and not yet deleted: still in the identity map, hidden
    /// from <c>Get</c>, deleted by the next flush (ADR-0007). A later <c>Add</c> of the instance
    /// cancels the delete: the entry is loaded again, or new if the session never saw the instance.
    /// </summary>
    Removed = 4,

    /// <summary>Deleted by the running flush; leaves the identity map when the flush succeeds.</summary>
    Deleting = 5,

    /// <summary>
    /// Deleted: no longer in the identity map and holding no entity. It only keeps the indices of
    /// the other entries valid.
    /// </summary>
    Gone = 6,
}
