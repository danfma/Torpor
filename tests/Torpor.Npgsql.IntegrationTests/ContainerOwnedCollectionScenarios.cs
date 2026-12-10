using Torpor.Npgsql.Scenarios.OwnedCollections;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="OwnedCollectionScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerOwnedCollectionScenarios(PostgresContainer database)
    : OwnedCollectionScenarios(database);
