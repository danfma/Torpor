using Torpor.Npgsql.Scenarios.Tenancy.Routing;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The schema route's checkout and reset lifecycle on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSchemaRouteScenarios(PostgresContainer database)
    : SchemaRouteScenarios(database);
