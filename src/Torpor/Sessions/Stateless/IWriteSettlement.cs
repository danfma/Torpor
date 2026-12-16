namespace Torpor.Sessions.Stateless;

/// <summary>
/// What the sender of a stateless session's writes asks of the session that owns it: whether the
/// user's transaction is current, and how a failure inside it is settled. The session keeps the
/// lifecycle, the sender only reports to it.
/// </summary>
internal interface IWriteSettlement
{
    /// <summary>Gets whether a transaction of the user's, begun on the session or supplied to it, is current.</summary>
    bool InTransaction { get; }

    /// <summary>
    /// Settles a failure after a statement may have reached the server, inside the user's
    /// transaction: it becomes rollback-only, or a supplied session is discarded.
    /// </summary>
    void FailedInsideTransaction();
}
