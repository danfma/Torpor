using Torpor.Npgsql.Scenarios.CompositeKeys;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="CompositeKeyScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerCompositeKeyScenarios(PostgresContainer database)
    : CompositeKeyScenarios(database);
