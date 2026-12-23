using Torpor.Npgsql.Scenarios.SchemaCreation;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="JoinTableSchemaScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerJoinTableSchemaScenarios(PostgresContainer database)
    : JoinTableSchemaScenarios(database);
