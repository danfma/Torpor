using Torpor.Npgsql.Scenarios.Modules;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="SchemaScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSchemaScenarios(PostgresContainer database)
    : SchemaScenarios(database);
