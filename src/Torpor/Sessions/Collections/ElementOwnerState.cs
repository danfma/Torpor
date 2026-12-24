namespace Torpor.Sessions.Collections;

/// <summary>What happened to an owner since a list of it was last brought up to date (ADR-0036).</summary>
internal enum ElementOwnerState
{
    /// <summary>Nothing: what the list knows still holds.</summary>
    Unchanged,

    /// <summary>A list of the owner was written: the rows may not be the ones this one knows.</summary>
    Written,

    /// <summary>The session stopped tracking the owner, so the list is detached.</summary>
    Removed,
}
