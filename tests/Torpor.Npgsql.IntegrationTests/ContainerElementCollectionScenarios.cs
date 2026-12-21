using Torpor.Npgsql.Scenarios.ElementCollections;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="ElementCollectionScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerElementCollectionScenarios(PostgresContainer database)
    : ElementCollectionScenarios(database);
