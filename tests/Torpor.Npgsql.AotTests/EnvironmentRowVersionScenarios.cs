using Torpor.Npgsql.Scenarios.RowVersions;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical database-generated version scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentRowVersionScenarios(EnvironmentDatabase database)
    : RowVersionScenarios(database);
