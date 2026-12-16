using Torpor.Npgsql.Scenarios.RowVersions;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>The converted and nullable version scenarios (ADR-0030) on real PostgreSQL under JIT.</summary>
[InheritsTests]
[ClassDataSource<PostgresContainer>(Shared = SharedType.PerTestSession)]
public sealed class ContainerConvertedVersionScenarios(PostgresContainer database)
    : ConvertedVersionScenarios(database);
