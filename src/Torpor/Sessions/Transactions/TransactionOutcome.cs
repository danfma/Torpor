namespace Torpor.Sessions.Transactions;

/// <summary>
/// How a <see cref="SessionTransaction"/> ended, as its owner is told (ADR-0033, Decision 3). A
/// unit of work discards itself unless the transaction committed; a session with no unit of work
/// discards itself only when the outcome is unknown.
/// </summary>
internal enum TransactionOutcome
{
    /// <summary>The commit succeeded.</summary>
    Committed,

    /// <summary>An explicit rollback, or a dispose without a commit, succeeded: nothing was kept.</summary>
    RolledBack,

    /// <summary>A commit or a rollback failed: the server transaction may still be open, or may have been kept.</summary>
    Unknown,
}
