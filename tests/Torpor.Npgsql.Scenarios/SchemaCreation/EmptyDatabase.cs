using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>A database of its own, empty, on the scenarios' server; disposing drops it.</summary>
internal sealed class EmptyDatabase : IAsyncDisposable
{
    private readonly ScenarioDatabase _server;
    private readonly string _name;

    private EmptyDatabase(ScenarioDatabase server, string name)
    {
        _server = server;
        _name = name;

        ConnectionString = new NpgsqlConnectionStringBuilder(server.ConnectionString)
        {
            Database = name,
        }.ConnectionString;

        DataSource = new NpgsqlSlimDataSourceBuilder(ConnectionString).EnableArrays().Build();
    }

    public string ConnectionString { get; }

    public NpgsqlDataSource DataSource { get; }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>The rows of a query, each column separated by a bar.</summary>
    public async Task<string> RowsAsync(string sql)
    {
        await using var command = DataSource.CreateCommand(sql);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();

        while (await reader.ReadAsync())
        {
            var values = new string[reader.FieldCount];

            for (var index = 0; index < values.Length; index++)
            {
                values[index] = reader.GetString(index);
            }

            rows.Add(string.Join('|', values));
        }

        return string.Join('\n', rows);
    }

    public async ValueTask DisposeAsync()
    {
        await DataSource.DisposeAsync();

        await using var drop = _server.DataSource.CreateCommand(
            $"DROP DATABASE {_name} WITH (FORCE)"
        );

        await drop.ExecuteNonQueryAsync();
    }

    public static async Task<EmptyDatabase> CreateAsync(ScenarioDatabase server)
    {
        var name = $"script_{Guid.NewGuid():N}";

        await using var create = server.DataSource.CreateCommand($"CREATE DATABASE {name}");

        await create.ExecuteNonQueryAsync();

        return new EmptyDatabase(server, name);
    }
}
