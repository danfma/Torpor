using Torpor.Npgsql.Scenarios.SchemaValidation;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="SchemaValidationScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerSchemaValidationScenarios(PostgresContainer database)
    : SchemaValidationScenarios(database);
