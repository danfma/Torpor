using Torpor.Npgsql.Scenarios.Tenancy.Routing;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Database and schema routing on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTenantRoutingScenarios(PostgresContainer database)
    : TenantRoutingScenarios(database);
