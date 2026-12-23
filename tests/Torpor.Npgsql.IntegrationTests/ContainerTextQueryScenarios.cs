using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The query text scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTextQueryScenarios(PostgresContainer database)
    : TextQueryScenarios(database);
