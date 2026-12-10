using System;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Locking;

/// <summary>
/// What a pessimistic lock asks of the user's transaction (ADR-0020), shared by every entry point
/// that locks: the transaction a lock needs before any statement, and the failure a stale row
/// causes in it. It reads the transaction from its source at each call and holds no state.
/// </summary>
/// <param name="transactions">The source of the session's user transaction.</param>
internal readonly struct LockTransactionRule(IUserTransactionSource transactions)
{
    /// <summary>
    /// Refuses a lock outside the user's transaction (ADR-0020, Decision 2): it would be released
    /// when its statement ends, before the caller sees the row. An implicit transaction does not
    /// count, because it ends with the statement or the flush that began it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session has no user transaction.</exception>
    public void RequireTransaction()
    {
        if (transactions.Current is null)
        {
            throw new InvalidOperationException(
                "A pessimistic lock lasts until its transaction ends: begin a transaction (session.BeginTransaction) before locking."
            );
        }
    }

    /// <summary>
    /// Fails the user's transaction because a lock found a stale entity (ADR-0020, Decision 7):
    /// nothing was written, but the session holds an instance it knows is stale, so the unit of work
    /// restarts as after a stale write (rollback-only, or the discard of a supplied session). Does
    /// nothing outside a user transaction.
    /// </summary>
    public void FailTransactionOfStaleRow() => transactions.Current?.FailedInside();

    /// <summary>
    /// Fails the user's transaction because a statement failed after it started (ADR-0020,
    /// Amendment 4): the statement may have written, so the unit of work cannot go on, whatever the
    /// failure was (rollback-only, or the discard of a supplied session). Does nothing outside a user
    /// transaction. A failure before the statement ran is a usage error and does not call it.
    /// </summary>
    public void FailTransactionOfFailedStatement() => transactions.Current?.FailedInside();
}
