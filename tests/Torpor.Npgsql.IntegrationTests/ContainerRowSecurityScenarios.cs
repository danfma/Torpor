using Torpor.Npgsql.Scenarios.RowSecurity;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="RowSecurityScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerRowSecurityScenarios(PostgresContainer database)
    : RowSecurityScenarios(database);
