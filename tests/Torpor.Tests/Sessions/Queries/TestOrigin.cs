using System;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Transactions;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>A query origin over a scripted connection whose flush execution a test chooses.</summary>
internal sealed class TestOrigin(
    SessionConnection connection,
    IFlushTarget flushing,
    QueryExecution execution
) : IFlushingQueryOrigin, ITrackedQueryOrigin
{
    public SessionConnection Connection => connection;

    public IUserTransactionSource Transactions { get; } = new UserTransaction();

    public IFlushTarget Flushing => flushing;

    public bool StagesEntities => Transactions.Current is null;

    public ReadMode ImplicitReadMode => ReadMode.Implicit(false);

    public ReadMode ExplicitReadMode(bool? readOnly) => ReadMode.Explicit(readOnly ?? false);

    public ValueConversions Conversions => throw new NotSupportedException();

    public void ThrowIfUnusable() { }

    public QueryExecution ExecutionFor(StatementKind kind) => execution;
}
