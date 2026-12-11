using Torpor.Npgsql.Scenarios.ReadOnly;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="ImmutableEntityScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentImmutableEntityScenarios(EnvironmentDatabase database)
    : ImmutableEntityScenarios(database);
