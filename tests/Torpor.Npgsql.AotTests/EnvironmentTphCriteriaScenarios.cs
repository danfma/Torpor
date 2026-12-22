using Torpor.Npgsql.Scenarios.Inheritance.Mapped;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="TphCriteriaScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentTphCriteriaScenarios(EnvironmentDatabase database)
    : TphCriteriaScenarios(database);
