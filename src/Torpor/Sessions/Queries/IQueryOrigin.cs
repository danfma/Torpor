using Torpor.Sessions.Connections;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// What a native query needs from the session that prepared it, its origin (ADR-0006, Decision 3;
/// ADR-0033): the usability check, the connection its command runs on, the user's transaction its
/// failure reaction reads, and whether entity rows stage. Flushing and tracking modes live on
/// <see cref="IFlushingQueryOrigin"/> and <see cref="IReadModeSource"/>, implemented only by
/// tracked sessions.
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
    /// Throws when the session can no longer run a statement: disposed
    /// (<see cref="System.ObjectDisposedException"/>) or discarded
    /// (<see cref="System.InvalidOperationException"/>).
    /// </summary>
    void ThrowIfUnusable();
}
