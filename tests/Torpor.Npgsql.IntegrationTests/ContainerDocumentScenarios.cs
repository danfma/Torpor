using Torpor.Npgsql.Scenarios.Documents;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="DocumentScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerDocumentScenarios(PostgresContainer database)
    : DocumentScenarios(database);
