using Torpor.Npgsql.Scenarios.Spike;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every spike scenario of <see cref="UnnestUpdateSpikeScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerUnnestUpdateSpikeScenarios(PostgresContainer database)
    : UnnestUpdateSpikeScenarios(database);
