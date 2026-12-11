using Torpor.Npgsql.Scenarios.Enums;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical enum scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentEnumScenarios(EnvironmentDatabase database)
    : EnumScenarios(database);
