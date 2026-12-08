using Torpor.Npgsql.Scenarios.Loading;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="KeyArrayScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentKeyArrayScenarios(EnvironmentDatabase database)
    : KeyArrayScenarios(database);
