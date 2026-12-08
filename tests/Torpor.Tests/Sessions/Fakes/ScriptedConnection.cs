using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A connection that reports open and begin to its <see cref="ScriptedDriver"/>, and reports itself
/// broken once the driver says so. Its async open is the base one, which runs the sync one unless
/// the token is already cancelled.
/// </summary>
internal sealed class ScriptedConnection : DbConnection
{
    private readonly ScriptedDriver _driver;

    private ConnectionState _state = ConnectionState.Closed;

    public ScriptedConnection(ScriptedDriver driver)
    {
        _driver = driver;
        driver.ConnectionCreated();
    }

    [AllowNull]
    public override string ConnectionString { get; set; } = "scripted";

    public override string Database => "scripted";

    public override string DataSource => "scripted";

    public override string ServerVersion => "0";

    public override ConnectionState State =>
        _state == ConnectionState.Open && _driver.Broken ? ConnectionState.Broken : _state;

    public override bool CanCreateBatch => _driver.SupportsBatches;

    public override void ChangeDatabase(string databaseName) { }

    public override void Open()
    {
        _driver.Open();
        _state = ConnectionState.Open;
    }

    public override void Close() => _state = ConnectionState.Closed;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        _driver.Begin();

        return new ScriptedTransaction(this, _driver);
    }

    protected override DbBatch CreateDbBatch() => new ScriptedBatch(_driver) { Connection = this };

    protected override DbCommand CreateDbCommand()
    {
        _driver.BeforeCommandCreation?.Invoke();

        return new ScriptedCommand(_driver) { Connection = this };
    }
}
