using Torpor.Npgsql.Scenarios.Inheritance;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="TphStatelessScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTphStatelessScenarios(EnvironmentDatabase database)
    : TphStatelessScenarios(database);
