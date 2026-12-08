using System;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The user's transaction as the session sees it (ADR-0006, Decisions 3 and 10; ADR-0018,
/// Decision 6): a <see cref="SessionTransaction"/> the session began, or the transaction the
/// application supplied. Its members are named for what the session asks of it, not for how an
/// implementation answers.
/// </summary>
internal interface IUserTransaction : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// A flush or a driver call failed inside the transaction, which the database may have
    /// aborted: a session's own transaction becomes rollback-only, and a supplied one discards the
    /// session.
    /// </summary>
    void FailedInside();

    /// <summary>
    /// Refuses <c>BeginTransaction</c> while this transaction is the user's.
    /// </summary>
    /// <exception cref="InvalidOperationException">Always.</exception>
    void RefuseBegin();
}
