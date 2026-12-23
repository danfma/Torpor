using Torpor.Npgsql.Scenarios.ManyToMany;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="ManyToManyScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentManyToManyScenarios(EnvironmentDatabase database)
    : ManyToManyScenarios(database);
