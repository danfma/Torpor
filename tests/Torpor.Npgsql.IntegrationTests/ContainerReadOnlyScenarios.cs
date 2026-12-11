using Torpor.Npgsql.Scenarios.ReadOnly;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The read-only query scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerReadOnlyScenarios(PostgresContainer database)
    : ReadOnlyScenarios(database);
