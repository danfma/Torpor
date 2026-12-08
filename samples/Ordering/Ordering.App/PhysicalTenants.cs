using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;
using Torpor.Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Ordering.App;

/// <summary>
/// The physically separated tenants of the routing walkthrough: one in a database of its own and
/// two in schemas of the primary database, each with the Ordering tables and a long-lived pool.
/// A real application provisions these ahead of time and reads them from trusted configuration;
/// the sample creates them, which needs CREATEDB and CREATE on the database, and drops them again.
/// </summary>
internal sealed class PhysicalTenants : IAsyncDisposable
{
    private readonly NpgsqlDataSource _primary;
    private readonly string _database;

    private PhysicalTenants(NpgsqlDataSource primary, string database, PhysicalTenant[] tenants)
    {
        _primary = primary;
        _database = database;
        All = tenants;
    }

    /// <summary>Gets every tenant with its route.</summary>
    public IReadOnlyList<PhysicalTenant> All { get; }

    /// <summary>Builds the immutable registry the session factory routes with.</summary>
    public TenantRoutes Routes() =>
        TenantRoutes.From(
            All.Select(tenant => KeyValuePair.Create(tenant.Identifier, tenant.Provider))
        );

    public async ValueTask DisposeAsync()
    {
        // The application owns the route pools: no session is open any more, so dispose them,
        // and only then drop what they pointed at.
        foreach (var tenant in All)
        {
            await tenant.Pool.DisposeAsync();
        }

        var schemas = string.Concat(
            All.Where(tenant => tenant.Schema is not null)
                .Select(tenant => $"DROP SCHEMA IF EXISTS {tenant.Schema!.Value.Quoted} CASCADE; ")
        );

        await using (var dropSchemas = _primary.CreateCommand(schemas))
        {
            await dropSchemas.ExecuteNonQueryAsync();
        }

        await using var dropDatabase = _primary.CreateCommand(
            $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)"
        );

        await dropDatabase.ExecuteNonQueryAsync();
    }

    public static async Task<PhysicalTenants> ProvisionAsync(
        string connectionString,
        NpgsqlDataSource primary
    )
    {
        var run = Guid.NewGuid().ToString("N");
        var database = $"ordering_tenant_{run}";
        var ddl = OrderingSchema.ReadPostgreSql();

        await using (var create = primary.CreateCommand($"CREATE DATABASE {database}"))
        {
            await create.ExecuteNonQueryAsync();
        }

        // Connection strings are assembled with the builder, never by concatenating a tenant's input.
        var databasePool = new NpgsqlSlimDataSourceBuilder(
            new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = database,
            }.ConnectionString
        ).Build();

        await using (var tables = databasePool.CreateCommand(ddl))
        {
            await tables.ExecuteNonQueryAsync();
        }

        var tenants = new[]
        {
            new PhysicalTenant("database", databasePool, database, null),
            await InSchemaAsync(connectionString, primary, $"tenant_{run}_north", ddl),
            // A schema name is one identifier, whatever it contains.
            await InSchemaAsync(connectionString, primary, $"Tenant \"South\", {run}", ddl),
        };

        return new PhysicalTenants(primary, database, tenants);
    }

    private static async Task<PhysicalTenant> InSchemaAsync(
        string connectionString,
        NpgsqlDataSource primary,
        string name,
        string ddl
    )
    {
        var schema = PostgreSqlSchemaName.From(name);

        // The route's own search path starts with pg_catalog, so DDL names its schema explicitly.
        await using (
            var create = primary.CreateCommand(
                $"CREATE SCHEMA {schema.Quoted}; SET search_path TO {schema.Quoted}; {ddl}; RESET search_path"
            )
        )
        {
            await create.ExecuteNonQueryAsync();
        }

        var pool = NpgsqlTenantSchema.CreateDataSource(connectionString, schema);
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;

        return new PhysicalTenant($"schema {schema.Quoted}", pool, database, schema);
    }
}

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
