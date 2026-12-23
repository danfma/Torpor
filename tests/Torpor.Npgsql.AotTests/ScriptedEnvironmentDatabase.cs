using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.AotTests;

/// <summary>
/// A database of its own on the <see cref="EnvironmentDatabase"/> server, whose scenario tables are
/// made by the creation script.
/// </summary>
public sealed class ScriptedEnvironmentDatabase : ScenarioDatabase
{
    private readonly string _name = $"scripted_{Guid.NewGuid():N}";

    protected override async Task<string> StartAsync()
    {
        var server = EnvironmentDatabase.ConfiguredConnectionString
            ?? throw new InvalidOperationException($"{EnvironmentDatabase.Variable} is not set.");

        await RunOnAsync(server, $"CREATE DATABASE {_name}");

        return new NpgsqlConnectionStringBuilder(server) { Database = _name }.ConnectionString;
    }

    protected override Task CreateBeforeScenarioSchemaAsync(NpgsqlDataSource dataSource) =>
        GeneratedSchema.CreateAsync(dataSource);

    protected override async ValueTask StopAsync()
    {
        if (EnvironmentDatabase.ConfiguredConnectionString is { } server)
        {
            await RunOnAsync(server, $"DROP DATABASE IF EXISTS {_name} WITH (FORCE)");
        }
    }

    private static async Task RunOnAsync(string connectionString, string sql)
    {
        await using var dataSource = new NpgsqlSlimDataSourceBuilder(connectionString).Build();
        await using var command = dataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }
}
