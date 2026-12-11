using Torpor.Npgsql.Scenarios.Enums;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>Enum columns of every storage, and their DDL, on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerEnumScenarios(PostgresContainer database) : EnumScenarios(database);
