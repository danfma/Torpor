using System.Data;
using System.Data.Common;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>A transaction that records commit and rollback.</summary>
internal sealed class FakeTransaction(FakeConnection connection, FakeDatabase database)
    : DbTransaction
{
    public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

    protected override DbConnection DbConnection => connection;

    public override void Commit() => database.Commit();

    public override void Rollback() => database.Rollback();

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            database.DisposeTransaction();
        }
    }
}
