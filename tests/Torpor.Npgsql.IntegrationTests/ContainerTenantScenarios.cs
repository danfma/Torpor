using Torpor.Npgsql.Scenarios.Tenancy;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Column isolation on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTenantScenarios(PostgresContainer database)
    : TenantScenarios(database);
