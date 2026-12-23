using Torpor.Conversion;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A tracked session as the origin of a statement that must not flush (ADR-0009, Decision 3): it
/// forwards the session's connection, transactions, read modes, usability check and staging flag,
/// while answering <see cref="ExecuteOnly.Instance"/> from <see cref="ExecutionFor"/> so
/// <see cref="QueryRun"/> runs it without flushing.
/// </summary>
/// <param name="session">The tracked session that runs the statement.</param>
internal sealed class UnflushedOrigin(ITrackedQueryOrigin session) : ITrackedQueryOrigin
{
    public SessionConnection Connection => session.Connection;

    public IUserTransactionSource Transactions => session.Transactions;

    public bool StagesEntities => session.StagesEntities;

    public ReadMode ImplicitReadMode => session.ImplicitReadMode;

    public ReadMode ExplicitReadMode(bool? readOnly) => session.ExplicitReadMode(readOnly);

    public ValueConversions Conversions => session.Conversions;

    public void ThrowIfUnusable() => session.ThrowIfUnusable();

    public QueryExecution ExecutionFor(StatementKind kind) => ExecuteOnly.Instance;
}
