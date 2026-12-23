using Torpor.Npgsql.Scenarios.Inheritance.Associations;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="TphAssociationScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTphAssociationScenarios(PostgresContainer database)
    : TphAssociationScenarios(database);
