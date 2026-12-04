using System;
using System.Data.Common;

namespace Torpor.Tests.Sql.Providers;

/// <summary>A data source that never connects, for a provider that performs no I/O.</summary>
internal sealed class NoopDataSource : DbDataSource
{
    public override string ConnectionString => "";

    protected override DbConnection CreateDbConnection() => throw new NotSupportedException();
}
