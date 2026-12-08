using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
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

    private readonly List<PhysicalTenant> _tenants = [];

    private PhysicalTenants(NpgsqlDataSource primary, string database)
    {
        _primary = primary;
        _database = database;
    }

    /// <summary>Gets every tenant with its route.</summary>
    public IReadOnlyList<PhysicalTenant> All => _tenants;

    /// <summary>Builds the immutable registry the session factory routes with.</summary>
    public TenantRoutes Routes() =>
        TenantRoutes.From(
            All.Select(tenant => KeyValuePair.Create(tenant.Identifier, tenant.Provider))
        );

    /// <summary>
    /// Disposes the pools and drops the database and schemas. A failure here is reported and not
    /// thrown, so it never replaces the failure, or the failed expectation, that ended the run.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            await DropEverythingAsync();
        }
        catch (Exception cleanup)
        {
            Console.Error.WriteLine($"Could not drop the provisioned tenants: {cleanup.Message}");
        }
    }

    private async Task DropEverythingAsync()
    {
        // The application owns the route pools: no session is open any more, so dispose them,
        // and only then drop what they pointed at. Each step runs even when an earlier one fails.
        try
        {
            foreach (var tenant in All)
            {
                await tenant.Pool.DisposeAsync();
            }
        }
        finally
        {
            try
            {
                await DropSchemasAsync();
            }
            finally
            {
                await DropDatabaseAsync();
            }
        }
    }

    private async Task DropSchemasAsync()
    {
        var schemas = string.Concat(
            All.Where(tenant => tenant.Schema is not null)
                .Select(tenant => $"DROP SCHEMA IF EXISTS {tenant.Schema!.Value.Quoted} CASCADE; ")
        );

        await using var dropSchemas = _primary.CreateCommand($"{schemas}SELECT 1");

        await dropSchemas.ExecuteNonQueryAsync();
    }

    private async Task DropDatabaseAsync()
    {
        await using var dropDatabase = _primary.CreateCommand(
            $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)"
        );

        await dropDatabase.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Asks the server: a connection string without <c>Database</c> connects to the database named
    /// after its user.
    /// </summary>
    public async Task<string> PrimaryDatabaseAsync(CancellationToken cancellationToken)
    {
        await using var command = _primary.CreateCommand(
            "SELECT pg_catalog.current_database()::text"
        );

        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task AddDatabaseAsync(
        string connectionString,
        CancellationToken cancellationToken
    )
    {
        await using (var create = _primary.CreateCommand($"CREATE DATABASE {_database}"))
        {
            await create.ExecuteNonQueryAsync(cancellationToken);
        }

        // Connection strings are assembled with the builder, never by concatenating a tenant's input.
        var pool = new NpgsqlSlimDataSourceBuilder(
            new NpgsqlConnectionStringBuilder(connectionString)
            {
                Database = _database,
            }.ConnectionString
        )
            .EnableArrays()
            .Build();

        _tenants.Add(new PhysicalTenant("database", pool, _database, null));

        await using var tables = pool.CreateCommand(OrderingSchema.ReadPostgreSql());

        await tables.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task AddSchemaAsync(
        string connectionString,
        string name,
        CancellationToken cancellationToken
    )
    {
        var schema = PostgreSqlSchemaName.From(name);
        var pool = NpgsqlTenantSchema.CreateDataSource(connectionString, schema);
        var database = await PrimaryDatabaseAsync(cancellationToken);

        _tenants.Add(new PhysicalTenant($"schema {schema.Quoted}", pool, database, schema));

        // The route's own search path starts with pg_catalog, where nothing can be created, so the
        // DDL runs on the primary pool with a search path of its own. Npgsql resets that pooled
        // connection before its next use even when the batch fails before RESET.
        await using var create = _primary.CreateCommand(
            $"CREATE SCHEMA {schema.Quoted}; SET search_path TO {schema.Quoted}; "
                + $"{OrderingSchema.ReadPostgreSql()}; RESET search_path"
        );

        await create.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task<PhysicalTenants> ProvisionAsync(
        string connectionString,
        NpgsqlDataSource primary,
        CancellationToken cancellationToken
    )
    {
        var run = Guid.NewGuid().ToString("N");
        var tenants = new PhysicalTenants(primary, $"ordering_tenant_{run}");

        try
        {
            await tenants.AddDatabaseAsync(connectionString, cancellationToken);

            await tenants.AddSchemaAsync(
                connectionString,
                $"tenant_{run}_north",
                cancellationToken
            );

            // A schema name is one identifier, whatever it contains.
            await tenants.AddSchemaAsync(
                connectionString,
                $"Tenant \"South\", {run}",
                cancellationToken
            );

            return tenants;
        }
        catch
        {
            // Whatever was provisioned before the failure is dropped again.
            await tenants.DisposeAsync();

            throw;
        }
    }
}
