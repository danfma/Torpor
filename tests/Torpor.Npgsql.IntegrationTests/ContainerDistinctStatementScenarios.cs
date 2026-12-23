using Torpor.Npgsql.Scenarios.Queries;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="DistinctStatementScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerDistinctStatementScenarios(PostgresContainer database)
    : DistinctStatementScenarios(database);
