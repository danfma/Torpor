using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The stateless transaction scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatelessTransactionScenarios(PostgresContainer database)
    : StatelessTransactionScenarios(database);
