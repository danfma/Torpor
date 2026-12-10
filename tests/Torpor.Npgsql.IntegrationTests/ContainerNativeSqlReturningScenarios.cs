using Torpor.Npgsql.Scenarios.NativeSql;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Runs every scenario of <see cref="NativeSqlReturningScenarios"/> under JIT against a Testcontainers PostgreSQL.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerNativeSqlReturningScenarios(PostgresContainer database)
    : NativeSqlReturningScenarios(database);
