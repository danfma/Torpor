using System;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Ordering.App;

/// <summary>One tenant of the routing walkthrough and the pool of its route.</summary>
internal sealed class PhysicalTenant(
    string label,
    NpgsqlDataSource pool,
    string? database,
    PostgreSqlSchemaName? schema
)
{
    public TenantIdentifier Identifier { get; } = TenantIdentifier.From(Guid.NewGuid());

    public string Label { get; } = label;

    public NpgsqlDataSource Pool { get; } = pool;

    public DatabaseProvider Provider { get; } = NpgsqlProvider.Create(pool);

    public string? Database { get; } = database;

    public PostgreSqlSchemaName? Schema { get; } = schema;
}
