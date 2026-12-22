using Torpor.Npgsql.Scenarios.Inheritance;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="TphRuntimeScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTphRuntimeScenarios(PostgresContainer database)
    : TphRuntimeScenarios(database);
