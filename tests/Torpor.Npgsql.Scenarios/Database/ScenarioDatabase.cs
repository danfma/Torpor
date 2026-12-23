using System;
using System.Threading.Tasks;
using Npgsql;
using TUnit.Core.Interfaces;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// The PostgreSQL database the scenarios run against, shared by every test of a session: each suite
/// decides where it comes from, and the base creates the schema and an unlogged data source for
/// verifying rows outside the session under test.
/// </summary>
public abstract class ScenarioDatabase : IAsyncInitializer, IAsyncDisposable
{
    private string? _connectionString;
    private NpgsqlDataSource? _dataSource;

    /// <summary>Gets the connection string, once initialized.</summary>
    public string ConnectionString =>
        _connectionString
        ?? throw new InvalidOperationException("The database is not initialized.");

    /// <summary>Gets a data source outside any session under test, for seeding and verifying rows.</summary>
    public NpgsqlDataSource DataSource =>
        _dataSource ?? throw new InvalidOperationException("The database is not initialized.");

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        _connectionString = await StartAsync();
        _dataSource = new NpgsqlSlimDataSourceBuilder(_connectionString).Build();

        await CreateBeforeScenarioSchemaAsync(_dataSource);
        await ScenarioSchema.CreateAsync(_dataSource);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }

        await StopAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>Makes the database available.</summary>
    /// <returns>Its connection string.</returns>
    protected abstract Task<string> StartAsync();

    /// <summary>
    /// Creates what a suite wants in place before the scenario tables, which are only created where
    /// missing: a table made here is the one the scenarios then use.
    /// </summary>
    protected virtual Task CreateBeforeScenarioSchemaAsync(NpgsqlDataSource dataSource) =>
        Task.CompletedTask;

    /// <summary>Releases the database, if the suite owns it.</summary>
    /// <returns>A task that completes when it is released.</returns>
    protected virtual ValueTask StopAsync() => ValueTask.CompletedTask;
}
