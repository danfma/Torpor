using System.Data;
using System.Data.Common;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>A transaction that does nothing; only its identity matters.</summary>
internal sealed class ScriptedTransaction(
    ScriptedConnection connection,
    ScriptedDriver? driver = null
) : DbTransaction
{
    public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

    protected override DbConnection DbConnection => connection;

    public override void Commit() => driver?.Commit();

    public override void Rollback() => driver?.Rollback();
}
