using System.Threading.Tasks;
using Testcontainers.PostgreSql;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>A throwaway PostgreSQL container (Docker), one per test session.</summary>
public sealed class PostgresContainer : ScenarioDatabase
{
    /// <summary>
    /// The image, kept in step with the postgres service of the CI aot job and with the copy in
    /// <c>tests/Torpor.Reference.NHibernate</c> (<c>ReferenceDatabase.Image</c>).
    /// </summary>
    public const string Image = "postgres:17-alpine";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    protected override async Task<string> StartAsync()
    {
        await _container.StartAsync();

        return _container.GetConnectionString();
    }

    protected override ValueTask StopAsync() => _container.DisposeAsync();
}
