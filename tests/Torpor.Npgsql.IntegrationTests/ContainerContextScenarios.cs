using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The session context scenarios on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerContextScenarios(PostgresContainer database)
    : ContextScenarios(database);
