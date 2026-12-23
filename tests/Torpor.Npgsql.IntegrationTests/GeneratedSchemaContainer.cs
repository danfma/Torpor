using System.Threading.Tasks;
using Npgsql;
using Testcontainers.PostgreSql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>A container of its own whose scenario tables are made by the creation script.</summary>
public sealed class GeneratedSchemaContainer : ScenarioDatabase
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(
        PostgresContainer.Image
    ).Build();

    protected override async Task<string> StartAsync()
    {
        await _container.StartAsync();

        return _container.GetConnectionString();
    }

    protected override Task CreateBeforeScenarioSchemaAsync(NpgsqlDataSource dataSource) =>
        GeneratedSchema.CreateAsync(dataSource);

    protected override ValueTask StopAsync() => _container.DisposeAsync();
}
