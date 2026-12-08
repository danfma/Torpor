using Torpor.Npgsql.Scenarios.Trees;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="SelfReferenceScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSelfReferenceScenarios(PostgresContainer database)
    : SelfReferenceScenarios(database);
