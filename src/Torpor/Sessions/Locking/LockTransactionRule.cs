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
    /// Fails the user's transaction (rollback-only, or the discard of a supplied session), for one of
    /// two reasons. A lock found a stale entity (ADR-0020, Decision 7): nothing was written, but the
    /// session holds an instance it knows is stale, so the unit of work restarts as after a stale
    /// write. Or the statement of <see cref="LockMode.Force"/> ran and its outcome cannot be taken
    /// (Amendment 4): it may have written, so the unit of work cannot go on. A failure before the
    /// statement ran is a usage error and does not call it. Does nothing outside a user transaction.
    /// </summary>
    public void FailTransaction() => transactions.Current?.FailedInside();
}
