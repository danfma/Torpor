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
}
