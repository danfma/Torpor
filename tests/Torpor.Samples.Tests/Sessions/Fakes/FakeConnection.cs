using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>A connection that records open, close and begin, and creates fake commands.</summary>
internal sealed class FakeConnection(FakeDatabase database) : DbConnection
{
    private ConnectionState _state = ConnectionState.Closed;

    [AllowNull]
    public override string ConnectionString { get; set; } = "fake";

    public override string Database => "fake";

    public override string DataSource => "fake";

    public override string ServerVersion => "0";

    public override ConnectionState State => _state;

    public override void ChangeDatabase(string databaseName) { }

    public override void Open()
    {
        _state = ConnectionState.Open;
        database.RecordEvent("open");
    }

    public override void Close()
    {
        if (_state == ConnectionState.Closed)
        {
            return;
        }

        _state = ConnectionState.Closed;
        database.RecordEvent("close");
    }

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        database.RecordEvent("begin");

        return new FakeTransaction(this, database);
    }

    protected override DbCommand CreateDbCommand() =>
        new FakeCommand(database) { Connection = this };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Close();
        }

        base.Dispose(disposing);
    }
}
