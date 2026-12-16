namespace Torpor.Sessions;

/// <summary>The lifecycle of a session, independent of its connection's availability.</summary>
public enum SessionState
{
    /// <summary>
    /// The session is usable, not necessarily committable: a failed flush (or, for a stateless
    /// session, a failed write) in its own transaction marks that transaction rollback-only without
    /// faulting the session.
    /// </summary>
    Open = 0,

    /// <summary>
    /// The session must be discarded: an <see cref="ISession"/>'s tracked state may not match the
    /// database, or an <see cref="IStatelessSession"/> sent a write whose outcome is unknown,
    /// failed to accept a committed write, or failed a database call inside a supplied transaction.
    /// </summary>
    Faulted = 1,

    /// <summary>The session has been disposed.</summary>
    Closed = 2,
}
