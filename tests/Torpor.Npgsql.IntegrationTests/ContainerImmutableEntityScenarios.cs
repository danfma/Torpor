using Torpor.Npgsql.Scenarios.ReadOnly;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The immutable entity scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerImmutableEntityScenarios(PostgresContainer database)
    : ImmutableEntityScenarios(database);
