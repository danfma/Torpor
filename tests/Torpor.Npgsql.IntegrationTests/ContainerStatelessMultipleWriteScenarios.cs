using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The multiple writes of a stateless session on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatelessMultipleWriteScenarios(PostgresContainer database)
    : StatelessMultipleWriteScenarios(database);
