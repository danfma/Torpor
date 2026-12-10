using Torpor.Npgsql.Scenarios.OwnerGuards;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="OwnerGuardScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerOwnerGuardScenarios(PostgresContainer database)
    : OwnerGuardScenarios(database);
