using Torpor.Npgsql.Scenarios.SqlQueries;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The <c>[Sql]</c> scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSqlQueryScenarios(PostgresContainer database)
    : SqlQueryScenarios(database);
