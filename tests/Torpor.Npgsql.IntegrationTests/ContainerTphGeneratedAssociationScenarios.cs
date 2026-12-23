using Torpor.Npgsql.Scenarios.Inheritance.Mapped;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="TphGeneratedAssociationScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerTphGeneratedAssociationScenarios(PostgresContainer database)
    : TphGeneratedAssociationScenarios(database);
