using Torpor.Sessions.Flushing;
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
    /// Gets whether the user began an explicit transaction: the one reading behind both how a
    /// statement is flushed (<see cref="ExecutionFor"/>) and whether entity rows are staged
    /// (ADR-0006, Decision 9).
    /// </summary>
    bool InExplicitTransaction { get; }

    /// <summary>
    /// Throws when the session can no longer run a statement: disposed
    /// (<see cref="System.ObjectDisposedException"/>) or discarded
    /// (<see cref="System.InvalidOperationException"/>).
    /// </summary>
    void ThrowIfUnusable();

    /// <summary>
    /// Finds or creates the session's tracker of <typeparamref name="TEntity"/> and pairs it with the
    /// entity's column maps, for the rows of one command.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    /// <returns>How the command's rows become entities.</returns>
    /// <exception cref="System.InvalidOperationException">The entity is not mapped in the session's factory.</exception>
    EntityRows<TEntity> EntityRowsOf<TEntity>(string commandText)
        where TEntity : class;

    /// <summary>Picks how a statement of <paramref name="kind"/> is flushed, by the current mode and transaction.</summary>
    /// <param name="kind">How the statement returns its result.</param>
    /// <returns>The execution.</returns>
    QueryExecution ExecutionFor(StatementKind kind);
}
