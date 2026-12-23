using Torpor.Conversion;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// What a native query and a projected criteria need from the session that prepared them, its origin (ADR-0006, Decision 3;
/// ADR-0033): the usability check, the connection its command runs on, the user's transaction its
/// failure reaction reads, whether entity rows stage, how each statement is flushed, and the value
/// conversions a projected criteria reads its result with. Origins
/// without pending writes answer <see cref="ExecuteOnly.Instance"/>; flushing origins also
/// implement <see cref="IFlushingQueryOrigin"/>. Tracking modes live on
/// <see cref="IReadModeSource"/>.
/// </summary>
internal interface IQueryOrigin
{
    /// <summary>Gets the connection that created the query's command.</summary>
    SessionConnection Connection { get; }

    /// <summary>Gets the source of the user's transaction, read when a driver call fails.</summary>
    IUserTransactionSource Transactions { get; }

    /// <summary>
    /// Gets whether entity queries run now stage their rows and publish on success (ADR-0006,
    /// Decision 9): <see langword="true"/> for a tracked session outside a user's transaction,
    /// <see langword="false"/> inside one or on a stateless session.
    /// </summary>
    bool StagesEntities { get; }

    /// <summary>
    /// Gets the factory's value conversions, which a projected result is read with. It is asked of
    /// the session so that no criteria holds a reference of its own.
    /// </summary>
    ValueConversions Conversions { get; }

    /// <summary>
    /// Throws when the session can no longer run a statement: disposed
    /// (<see cref="System.ObjectDisposedException"/>) or discarded
    /// (<see cref="System.InvalidOperationException"/>).
    /// </summary>
    void ThrowIfUnusable();

    /// <summary>
    /// Picks how a statement of <paramref name="kind"/> executes, by the session's flush policy and
    /// transaction. An origin without pending writes answers <see cref="ExecuteOnly.Instance"/>.
    /// </summary>
    /// <param name="kind">How the statement returns its result.</param>
    /// <returns>The execution.</returns>
    QueryExecution ExecutionFor(StatementKind kind);
}
