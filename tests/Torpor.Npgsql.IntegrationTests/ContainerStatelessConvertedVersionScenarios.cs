using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The stateless converted-version scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatelessConvertedVersionScenarios(PostgresContainer database)
    : StatelessConvertedVersionScenarios(database);
