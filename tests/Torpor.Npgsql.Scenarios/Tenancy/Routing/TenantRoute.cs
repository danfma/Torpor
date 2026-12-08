using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>
/// One physical tenant route of a scenario, a schema or a database of its own holding the routed
/// tables, with the pool Torpor's sessions use and plain administrator access to its rows.
/// Disposing drops the pool and then the schema or database.
/// </summary>
internal sealed class TenantRoute : IAsyncDisposable
{
    /// <summary>The routed tables: the tenant fixtures and a global, routed-only <c>topics</c>.</summary>
    private const string Ddl = """
        CREATE TABLE topics (code text PRIMARY KEY, title text NOT NULL);
        CREATE TABLE tenant_folders (
            id uuid NOT NULL, tenant_id uuid NOT NULL, title text NOT NULL, version integer NOT NULL,
            PRIMARY KEY (tenant_id, id)
        );
        CREATE TABLE tenant_documents (
            id uuid NOT NULL, tenant_id uuid NOT NULL, title text NOT NULL, folder_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, folder_id) REFERENCES tenant_folders (tenant_id, id)
        );
        """;

    private readonly NpgsqlDataSource _administrator;
    private readonly NpgsqlDataSource? _ownedAdministrator;
    private readonly string _qualifier;
    private readonly string _drop;
    private readonly NpgsqlDataSource _server;
    private readonly CommandLog _log;

    private TenantRoute(
        NpgsqlDataSource pool,
        CommandLog log,
        string applicationName,
        NpgsqlDataSource server,
        NpgsqlDataSource administrator,
        NpgsqlDataSource? ownedAdministrator,
        string qualifier,
        string drop
    )
    {
        Pool = pool;
        Provider = NpgsqlProvider.Create(pool);
        Backends = new ServerBackends(server, applicationName);
        _log = log;
        _server = server;
        _administrator = administrator;
        _ownedAdministrator = ownedAdministrator;
        _qualifier = qualifier;
        _drop = drop;
    }

    /// <summary>Gets the tenant the scenario registers this route for.</summary>
    public TenantIdentifier Tenant { get; } = TenantIdentifier.From(Guid.NewGuid());

    /// <summary>Gets the route's pool, the data source of <see cref="Provider"/>.</summary>
    public NpgsqlDataSource Pool { get; }

    /// <summary>Gets the route's provider.</summary>
    public DatabaseProvider Provider { get; }

    /// <summary>Gets the server processes behind the route's pool.</summary>
    public ServerBackends Backends { get; }

    /// <summary>Gets the statements the route's pool sent, one round trip per line.</summary>
    public string Statements => _log.Statements;

    public async Task SeedTopicAsync(string code, string title) =>
        await ExecuteAsync(
            $"INSERT INTO {_qualifier}topics (code, title) VALUES ($1, $2)",
            code,
            title
        );

    public async Task<string?> TopicTitleAsync(string code) =>
        (string?)await ScalarAsync($"SELECT title FROM {_qualifier}topics WHERE code = $1", code);

    public async Task<long> TopicCountAsync() =>
        (long)(await ScalarAsync($"SELECT count(*) FROM {_qualifier}topics"))!;

    public async Task SeedFolderAsync(Guid id, Guid tenant, string title) =>
        await ExecuteAsync(
            $"INSERT INTO {_qualifier}tenant_folders VALUES ($1, $2, $3, 0)",
            id,
            tenant,
            title
        );

    public async Task SeedDocumentAsync(Guid id, Guid tenant, string title, Guid folder) =>
        await ExecuteAsync(
            $"INSERT INTO {_qualifier}tenant_documents VALUES ($1, $2, $3, $4)",
            id,
            tenant,
            title,
            folder
        );

    public async Task<string?> FolderTitleAsync(Guid id) =>
        (string?)
            await ScalarAsync($"SELECT title FROM {_qualifier}tenant_folders WHERE id = $1", id);

    public async Task<long> DocumentCountAsync() =>
        (long)(await ScalarAsync($"SELECT count(*) FROM {_qualifier}tenant_documents"))!;

    /// <summary>Runs administrator SQL on the route's database, outside the pool under test.</summary>
    public async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = Command(sql, parameters);

        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await Pool.DisposeAsync();

        if (_ownedAdministrator is not null)
        {
            await _ownedAdministrator.DisposeAsync();
        }

        await using var command = _server.CreateCommand(_drop);

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Creates a schema with the routed tables and the route's schema-configured pool.</summary>
    /// <param name="database">The scenario database.</param>
    /// <param name="schema">The schema to create; dropped on dispose.</param>
    /// <param name="tune">Adjusts the pool's connection string (pool size, role).</param>
    /// <returns>The route.</returns>
    public static async Task<TenantRoute> InSchemaAsync(
        ScenarioDatabase database,
        PostgreSqlSchemaName schema,
        Action<NpgsqlConnectionStringBuilder>? tune = null
    )
    {
        await using (
            var create = database.DataSource.CreateCommand(
                $"CREATE SCHEMA {schema.Quoted}; SET search_path TO {schema.Quoted}; {Ddl}; RESET search_path"
            )
        )
        {
            await create.ExecuteNonQueryAsync();
        }

        return OverSchema(database, schema, $"DROP SCHEMA IF EXISTS {schema.Quoted} CASCADE", tune);
    }

    /// <summary>
    /// A schema route whose schema is not created (or was created by the caller): its pool is
    /// configured as any other, and the scenario decides what the server holds.
    /// </summary>
    public static TenantRoute OverSchema(
        ScenarioDatabase database,
        PostgreSqlSchemaName schema,
        string drop,
        Action<NpgsqlConnectionStringBuilder>? tune = null
    )
    {
        var log = new CommandLog();
        var applicationName = $"torpor-route-{Guid.NewGuid():N}";
        var settings = Settings(database.ConnectionString, applicationName, tune);

        var pool = NpgsqlTenantSchema.CreateDataSource(settings.ConnectionString, schema, builder =>
            builder.UseLoggerFactory(log)
        );

        return new TenantRoute(
            pool,
            log,
            applicationName,
            database.DataSource,
            database.DataSource,
            null,
            $"{schema.Quoted}.",
            drop
        );
    }

    /// <summary>Creates a database with the routed tables in its public schema and its own pool.</summary>
    /// <param name="database">The scenario database, whose user may create databases.</param>
    /// <returns>The route.</returns>
    public static async Task<TenantRoute> InDatabaseAsync(ScenarioDatabase database)
    {
        var name = $"torpor_route_{Guid.NewGuid():N}";

        await using (var create = database.DataSource.CreateCommand($"CREATE DATABASE {name}"))
        {
            await create.ExecuteNonQueryAsync();
        }

        var log = new CommandLog();
        var applicationName = $"torpor-route-{Guid.NewGuid():N}";
        var settings = Settings(database.ConnectionString, applicationName, null);

        settings.Database = name;

        var administrator = new NpgsqlSlimDataSourceBuilder(
            new NpgsqlConnectionStringBuilder(database.ConnectionString)
            {
                Database = name,
            }.ConnectionString
        ).Build();

        await using (var tables = administrator.CreateCommand(Ddl))
        {
            await tables.ExecuteNonQueryAsync();
        }

        var pool = new NpgsqlSlimDataSourceBuilder(settings.ConnectionString)
            .UseLoggerFactory(log)
            .Build();

        return new TenantRoute(
            pool,
            log,
            applicationName,
            database.DataSource,
            administrator,
            administrator,
            "",
            $"DROP DATABASE IF EXISTS {name} WITH (FORCE)"
        );
    }

    private static NpgsqlConnectionStringBuilder Settings(
        string connectionString,
        string applicationName,
        Action<NpgsqlConnectionStringBuilder>? tune
    )
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            ApplicationName = applicationName,
            // The data source would otherwise drop the password a role-switching scenario reads back.
            PersistSecurityInfo = true,
        };

        tune?.Invoke(settings);

        return settings;
    }

    private async Task<object?> ScalarAsync(string sql, params object[] parameters)
    {
        await using var command = Command(sql, parameters);

        return await command.ExecuteScalarAsync();
    }

    private NpgsqlCommand Command(string sql, object[] parameters)
    {
        var command = _administrator.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(Parameter(parameter));
        }

        return command;
    }

    private static NpgsqlParameter Parameter(object value) =>
        value switch
        {
            Guid guid => new NpgsqlParameter<Guid> { TypedValue = guid },
            string text => new NpgsqlParameter<string> { TypedValue = text },
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported seed."),
        };
}
