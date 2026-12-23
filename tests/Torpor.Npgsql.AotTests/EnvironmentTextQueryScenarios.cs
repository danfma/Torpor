using Torpor.Npgsql.Scenarios.Contexts;

namespace Torpor.Npgsql.AotTests;

/// <summary>The identical query text scenarios as a native executable.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTextQueryScenarios(EnvironmentDatabase database)
    : TextQueryScenarios(database);
