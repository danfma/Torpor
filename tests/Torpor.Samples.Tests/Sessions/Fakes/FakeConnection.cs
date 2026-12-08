using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A connection that records open, close and begin, and creates fake commands and, when the
/// database supports them, fake batches. It reports itself broken once an injected failure broke
/// the connection.
/// </summary>
internal sealed class FakeConnection : DbConnection
{
    private readonly FakeDatabase _database;

    private ConnectionState _state = ConnectionState.Closed;

    public FakeConnection(FakeDatabase database)
    {
        _database = database;
        database.ConnectionCreated();
    }

    [AllowNull]
    public override string ConnectionString { get; set; } = "fake";

    public override string Database => "fake";

    public override string DataSource => "fake";

    public override string ServerVersion => "0";

    public override bool CanCreateBatch => _database.SupportsBatches;

    public override ConnectionState State =>
        _state == ConnectionState.Open && _database.ConnectionBroken
            ? ConnectionState.Broken
            : _state;

    public override void ChangeDatabase(string databaseName) { }

    /// <summary>Gets the number of times anyone opened this connection.</summary>
    public int Opens { get; private set; }

    /// <summary>Gets the number of times anyone closed it while it was open.</summary>
    public int Closes { get; private set; }

    /// <summary>Gets the number of times anyone disposed it.</summary>
    public int Disposals { get; private set; }

    public override void Open()
    {
        Opens++;
        _database.Open();
        _state = ConnectionState.Open;
    }

    public override void Close()
    {
        if (_state == ConnectionState.Closed)
        {
            return;
        }

        Closes++;
        _state = ConnectionState.Closed;
        _database.RecordEvent("close");
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        _database.RecordEvent("begin");

        return new FakeTransaction(this, _database);
    }

    protected override DbCommand CreateDbCommand() =>
        new FakeCommand(_database) { Connection = this };

    protected override DbBatch CreateDbBatch() => new FakeBatch(_database) { Connection = this };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Disposals++;
            Close();
        }

        base.Dispose(disposing);
    }
}
