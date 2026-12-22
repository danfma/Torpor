using Torpor.Npgsql.Scenarios.Inheritance;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="TphStatelessScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTphStatelessScenarios(PostgresContainer database)
    : TphStatelessScenarios(database);
