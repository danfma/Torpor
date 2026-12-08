using Torpor.Npgsql.Scenarios.RowVersions;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The database-generated version (<c>xmin</c>) on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerRowVersionScenarios(PostgresContainer database)
    : RowVersionScenarios(database);
