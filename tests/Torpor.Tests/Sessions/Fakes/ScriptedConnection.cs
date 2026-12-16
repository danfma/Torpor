using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A connection that reports open and begin to its <see cref="ScriptedDriver"/>, and reports itself
/// broken once the driver says so. Its async open and begin are the base ones, which run the sync
/// ones unless the token is already cancelled, unless the driver ignores cancellation.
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

    public override Task OpenAsync(CancellationToken cancellationToken)
    {
        if (!_driver.IgnoresCancellation)
        {
            return base.OpenAsync(cancellationToken);
        }

        Open();

        return Task.CompletedTask;
    }

    public override void Close() => _state = ConnectionState.Closed;

    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel)
    {
        _driver.Begin();

        return new ScriptedTransaction(this, _driver);
    }

    protected override ValueTask<DbTransaction> BeginDbTransactionAsync(
        IsolationLevel isolationLevel,
        CancellationToken cancellationToken
    ) =>
        _driver.IgnoresCancellation
            ? new ValueTask<DbTransaction>(BeginDbTransaction(isolationLevel))
            : base.BeginDbTransactionAsync(isolationLevel, cancellationToken);

    protected override DbBatch CreateDbBatch() => new ScriptedBatch(_driver) { Connection = this };

    protected override DbCommand CreateDbCommand()
    {
        _driver.BeforeCommandCreation?.Invoke();

        return new ScriptedCommand(_driver) { Connection = this };
    }
}
