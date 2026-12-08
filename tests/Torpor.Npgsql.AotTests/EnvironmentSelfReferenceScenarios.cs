using Torpor.Npgsql.Scenarios.Trees;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="SelfReferenceScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSelfReferenceScenarios(EnvironmentDatabase database)
    : SelfReferenceScenarios(database);
