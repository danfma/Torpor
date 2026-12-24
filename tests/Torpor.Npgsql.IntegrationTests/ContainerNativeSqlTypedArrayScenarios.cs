using Torpor.Npgsql.Scenarios.NativeSql;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="NativeSqlTypedArrayScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerNativeSqlTypedArrayScenarios(PostgresContainer database)
    : NativeSqlTypedArrayScenarios(database);
