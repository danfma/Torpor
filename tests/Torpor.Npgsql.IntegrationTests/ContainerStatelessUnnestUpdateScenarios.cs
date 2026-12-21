using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Single-statement unnest <c>UpdateMultiple</c> scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatelessUnnestUpdateScenarios(PostgresContainer database)
    : StatelessUnnestUpdateScenarios(database);
