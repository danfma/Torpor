using Torpor.Npgsql.Scenarios.ProjectedReads;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="CriteriaProjectionScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerCriteriaProjectionScenarios(PostgresContainer database)
    : CriteriaProjectionScenarios(database);
