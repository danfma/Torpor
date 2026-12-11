using Torpor.Npgsql.Scenarios.CompositeKeys;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="CompositeKeyScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentCompositeKeyScenarios(EnvironmentDatabase database)
    : CompositeKeyScenarios(database);
