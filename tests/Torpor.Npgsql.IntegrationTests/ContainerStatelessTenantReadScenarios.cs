using Torpor.Npgsql.Scenarios.Stateless;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Stateless tenant-scoped reads on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatelessTenantReadScenarios(PostgresContainer database)
    : StatelessTenantReadScenarios(database);
