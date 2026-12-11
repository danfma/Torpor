using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// What a native query needs from the session that prepared it, its origin (ADR-0006, Decision 3):
/// the usability check, the connection its command runs on, the user's transaction its failure
/// reaction reads, and how the session flushes before it. It keeps the query independent of the
/// session class.
/// </summary>
internal interface IQueryOrigin
{
    /// <summary>Gets the connection that created the query's command.</summary>
    SessionConnection Connection { get; }

    /// <summary>Gets the source of the user's transaction, read when a driver call fails.</summary>
    IUserTransactionSource Transactions { get; }

    /// <summary>Gets the session as its flush policy sees it.</summary>
    IFlushTarget Flushing { get; }

    /// <summary>
    /// Gets whether the user's transaction (a <c>SessionTransaction</c>, or the application's
    /// supplied one) is active: the one reading behind both how a statement is flushed
    /// (<see cref="ExecutionFor"/>) and whether entity rows are staged (ADR-0006, Decision 9).
    /// </summary>
    bool InUserTransaction { get; }

    /// <summary>
    /// Gets the mode of an implicit read, the one resolver of it (ADR-0032, Decision 3): a lazy or
    /// batched collection load, <c>Initialize</c>, or an association a <c>Get</c> initializes, in the
    /// session's <c>DefaultReadOnly</c> mode as it stands when the read runs, promoting nothing
    /// (Decisions 1 and 5).
    /// </summary>
    ReadMode ImplicitReadMode { get; }

    /// <summary>
    /// Resolves the mode of an explicit read, the one resolver of it (ADR-0032, Decision 3): a
    /// <c>Get</c>, or a query the application runs with its fetches, in the query's own mode when it
    /// gives one and in the session's <c>DefaultReadOnly</c> mode as it stands when the read runs
    /// otherwise (Decision 1); a writable one promotes the read-only instances it meets (Decision 5).
    /// </summary>
    /// <param name="readOnly">The query's own mode, or <see langword="null"/> when it gives none.</param>
    /// <returns>The read's mode.</returns>
    ReadMode ExplicitReadMode(bool? readOnly);

    /// <summary>
    /// Throws when the session can no longer run a statement: disposed
    /// (<see cref="System.ObjectDisposedException"/>) or discarded
    /// (<see cref="System.InvalidOperationException"/>).
    /// </summary>
    void ThrowIfUnusable();

    /// <summary>Picks how a statement of <paramref name="kind"/> is flushed, by the current mode and transaction.</summary>
    /// <param name="kind">How the statement returns its result.</param>
    /// <returns>The execution.</returns>
    QueryExecution ExecutionFor(StatementKind kind);
}
