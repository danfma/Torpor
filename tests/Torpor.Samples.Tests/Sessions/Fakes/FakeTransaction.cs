using System.Data;
using System.Data.Common;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A transaction that records commit, rollback and dispose, whoever calls them, and, like Npgsql,
/// refuses to be given to a command once it completed. A test can point its
/// <see cref="DbTransaction.Connection"/> at another connection or at none.
/// </summary>
internal sealed class FakeTransaction(FakeConnection connection, FakeDatabase database)
    : DbTransaction
{
    private DbConnection? _reportedConnection = connection;

    public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;

    /// <summary>Gets the number of commits asked of this transaction.</summary>
    public int Commits { get; private set; }

    /// <summary>Gets the number of rollbacks asked of this transaction.</summary>
    public int Rollbacks { get; private set; }

    /// <summary>Gets the number of disposals of this transaction.</summary>
    public int Disposals { get; private set; }

    /// <summary>Gets a value indicating whether the transaction committed or rolled back.</summary>
    public bool Completed { get; private set; }

    protected override DbConnection? DbConnection => _reportedConnection;

    /// <summary>Makes <see cref="DbTransaction.Connection"/> answer with another connection, or none.</summary>
    /// <param name="reported">The connection to report; <see langword="null"/> for none.</param>
    public void ReportsConnection(DbConnection? reported) => _reportedConnection = reported;

    public override void Commit()
    {
        Commits++;
        database.Commit();
        Completed = true;
    }

    public override void Rollback()
    {
        Rollbacks++;
        database.Rollback();
        Completed = true;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing)
        {
            Disposals++;
            database.DisposeTransaction();
        }
    }
}
