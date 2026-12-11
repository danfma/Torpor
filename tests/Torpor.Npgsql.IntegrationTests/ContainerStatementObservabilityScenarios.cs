using Torpor.Npgsql.Scenarios.Observability;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Statement observability on real PostgreSQL under JIT (ADR-0028).</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerStatementObservabilityScenarios(PostgresContainer database)
    : StatementObservabilityScenarios(database);
