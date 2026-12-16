using System;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The exception both sessions raise when a write succeeded but accepting what it stored failed
/// (ADR-0030, Decision 5; ADR-0033, Decision 3): the cause is wrapped, and the message says whether
/// the writes are committed or still inside the active transaction, because that decides what the
/// caller must do next. <see cref="OutOfMemoryException"/> is not wrapped; callers rethrow it.
/// </summary>
internal static class AcceptanceFailure
{
    /// <summary>Creates the exception for a failed acceptance.</summary>
    /// <param name="cause">What the acceptance threw.</param>
    /// <param name="inTransaction">Whether a user's transaction is active, so the writes are not committed yet.</param>
    /// <param name="subject">What wrote: "The flush" or "The call".</param>
    /// <param name="accepted">What was being accepted: "its written entries" or "its written versions".</param>
    /// <param name="state">What may no longer match the database: "the session's tracked state" or "the entity's versions".</param>
    /// <returns>The exception, not thrown.</returns>
    public static InvalidOperationException Of(
        Exception cause,
        bool inTransaction,
        string subject,
        string accepted,
        string state
    ) =>
        new(
            inTransaction
                ? $"{subject} wrote inside the active transaction, but accepting {accepted} failed, so the transaction must be rolled back and {state} may no longer match the database. The session must be discarded."
                : $"{subject} committed, but accepting {accepted} failed, so {state} may no longer match the database. The session must be discarded.",
            cause
        );
}
