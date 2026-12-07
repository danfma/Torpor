using Torpor.Npgsql.Scenarios.Albums;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="AlbumScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerAlbumScenarios(PostgresContainer database) : AlbumScenarios(database);
