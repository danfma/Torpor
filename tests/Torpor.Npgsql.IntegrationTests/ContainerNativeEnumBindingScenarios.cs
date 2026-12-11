using Torpor.Npgsql.Scenarios.Enums;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>A native PostgreSQL enum bound with its database type on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerNativeEnumBindingScenarios(PostgresContainer database)
    : NativeEnumBindingScenarios(database);
