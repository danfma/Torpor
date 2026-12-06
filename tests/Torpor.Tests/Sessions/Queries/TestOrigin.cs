using System;
using Torpor.Sessions;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Transactions;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>A query origin over a scripted connection whose flush execution a test chooses.</summary>
internal sealed class TestOrigin(
    SessionConnection connection,
    IFlushTarget flushing,
    QueryExecution execution
) : IQueryOrigin
{
    public SessionConnection Connection => connection;

    public IUserTransactionSource Transactions { get; } = new UserTransaction();

    public IFlushTarget Flushing => flushing;

    public bool InExplicitTransaction => Transactions.Current is not null;

    public void ThrowIfUnusable() { }

    public QueryExecution ExecutionFor(StatementKind kind) => execution;

    public EntityRows<TEntity> EntityRowsOf<TEntity>(string commandText)
        where TEntity : class => throw new NotSupportedException();
}
