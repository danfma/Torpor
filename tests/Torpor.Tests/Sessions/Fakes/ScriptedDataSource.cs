using System.Data.Common;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>A data source whose connections follow a <see cref="ScriptedDriver"/>.</summary>
internal sealed class ScriptedDataSource(ScriptedDriver driver) : DbDataSource
{
    public override string ConnectionString => "scripted";

    protected override DbConnection CreateDbConnection() => new ScriptedConnection(driver);
}
