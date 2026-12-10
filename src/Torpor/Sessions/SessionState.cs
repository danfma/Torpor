namespace Torpor.Sessions;

/// <summary>The lifecycle of a session, independent of its connection's availability.</summary>
public enum SessionState
{
    /// <summary>
    /// The session is usable, not necessarily committable: a failed flush in its own transaction
    /// marks that transaction rollback-only without faulting the session.
    /// </summary>
    Open = 0,

    /// <summary>The session must be discarded because its tracked state may not match the database.</summary>
    Faulted = 1,

    /// <summary>The session has been disposed.</summary>
    Closed = 2,
}
