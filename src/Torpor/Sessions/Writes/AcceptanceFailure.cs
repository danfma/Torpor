using System;

namespace Torpor.Sessions.Writes;

/// <summary>
/// The exception both sessions raise when a write succeeded but accepting what it stored failed
/// (ADR-0030, Decision 5; ADR-0033, Decision 3): the cause is wrapped, and the message says whether
/// the writes are committed or still inside the active transaction, because that decides what the
/// caller must do next, which differs: the stateful session is discarded either way, while the
/// stateless one only needs its transaction rolled back and its entity read again.
/// <see cref="OutOfMemoryException"/> is not wrapped; callers rethrow it.
/// </summary>
internal static class AcceptanceFailure
{
    /// <summary>Creates the exception for <c>ISession</c>, which must be discarded in both cases.</summary>
    /// <param name="cause">What the acceptance threw.</param>
    /// <param name="inTransaction">Whether a user's transaction is active, so the writes are not committed yet.</param>
    /// <returns>The exception, not thrown.</returns>
    public static InvalidOperationException ForSession(Exception cause, bool inTransaction) =>
        new(
            inTransaction
                ? "The flush wrote inside the active transaction, but accepting its written entries failed, so the transaction must be rolled back and the session's tracked state may no longer match the database. The session must be discarded."
                : "The flush committed, but accepting its written entries failed, so the session's tracked state may no longer match the database. The session must be discarded.",
            cause
        );

    /// <summary>
    /// Creates the exception for <c>IStatelessSession</c>, which keeps nothing tracked: after a commit
    /// the session must be discarded (it is faulted), but inside a transaction a rollback is enough
    /// and the entity is read again.
    /// </summary>
    /// <param name="cause">What the acceptance threw.</param>
    /// <param name="inTransaction">Whether a user's transaction is active, so the write is not committed yet.</param>
    /// <returns>The exception, not thrown.</returns>
    public static InvalidOperationException ForStatelessSession(
        Exception cause,
        bool inTransaction
    ) =>
        new(
            inTransaction
                ? "The call wrote inside the active transaction, but accepting its written versions failed, so the entity's versions may no longer match the database. Roll the transaction back and read the entity again."
                : "The call committed, but accepting its written versions failed, so the entity's versions may no longer match the database. The session must be discarded.",
            cause
        );
}
