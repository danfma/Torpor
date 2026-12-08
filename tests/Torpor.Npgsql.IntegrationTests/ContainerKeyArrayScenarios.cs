using Torpor.Npgsql.Scenarios.Loading;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="KeyArrayScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerKeyArrayScenarios(PostgresContainer database)
    : KeyArrayScenarios(database);
