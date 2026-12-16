using Torpor.Npgsql.Scenarios.RowVersions;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical converted and nullable version scenarios (ADR-0030) as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentConvertedVersionScenarios(EnvironmentDatabase database)
    : ConvertedVersionScenarios(database);
