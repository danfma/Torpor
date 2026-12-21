using Torpor.Npgsql.Scenarios.Jsonb;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="JsonbCriteriaScenarios"/> under JIT against Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerJsonbCriteriaScenarios(PostgresContainer database)
    : JsonbCriteriaScenarios(database);
