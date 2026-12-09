namespace Torpor.Sessions;

/// <summary>The lifecycle of a session, independent of its connection's availability.</summary>
public enum SessionState
{
    /// <summary>The session is usable.</summary>
    Open,

    /// <summary>The session must be discarded because its tracked state may not match the database.</summary>
    Faulted,

    /// <summary>The session has been disposed.</summary>
    Closed,
}
