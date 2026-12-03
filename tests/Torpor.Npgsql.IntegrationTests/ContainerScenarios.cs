using Torpor.Npgsql.Scenarios;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="NpgsqlScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerScenarios(PostgresContainer database) : NpgsqlScenarios(database);
