using Torpor.Npgsql.Scenarios.ManyToMany;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="ManyToManyScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerManyToManyScenarios(PostgresContainer database)
    : ManyToManyScenarios(database);
