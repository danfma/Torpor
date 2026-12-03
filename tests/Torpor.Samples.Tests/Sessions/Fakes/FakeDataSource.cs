using System.Data.Common;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>A data source whose connections talk to a <see cref="FakeDatabase"/>.</summary>
internal sealed class FakeDataSource(FakeDatabase database) : DbDataSource
{
    public override string ConnectionString => "fake";

    protected override DbConnection CreateDbConnection() => new FakeConnection(database);
}
