using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A session as the origin of a statement that must not flush (ADR-0009, Decision 3): everything is
/// the session's own, but the statement runs with <see cref="ExecuteOnly"/>, whatever the flush
/// mode, like a lazy load, which flushes nothing (ADR-0008).
/// </summary>
/// <param name="session">The session that runs the statement.</param>
internal sealed class UnflushedOrigin(IQueryOrigin session) : IQueryOrigin
{
    public SessionConnection Connection => session.Connection;

    public IUserTransactionSource Transactions => session.Transactions;

    public IFlushTarget Flushing => session.Flushing;

    public bool InUserTransaction => session.InUserTransaction;

    public ReadMode ImplicitReadMode => session.ImplicitReadMode;

    public ReadMode ExplicitReadMode(bool? readOnly) => session.ExplicitReadMode(readOnly);

    public void ThrowIfUnusable() => session.ThrowIfUnusable();

    public QueryExecution ExecutionFor(StatementKind kind) => ExecuteOnly.Instance;
}
