using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The query function scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerFunctionQueryScenarios(PostgresContainer database)
    : FunctionQueryScenarios(database);
