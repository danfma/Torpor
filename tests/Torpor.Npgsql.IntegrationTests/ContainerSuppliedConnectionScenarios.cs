using Torpor.Npgsql.Scenarios.SuppliedConnection;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="SuppliedConnectionScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSuppliedConnectionScenarios(PostgresContainer database)
    : SuppliedConnectionScenarios(database);
