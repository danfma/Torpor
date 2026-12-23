using Torpor.Npgsql.Scenarios.ProjectedReads;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="CriteriaProjectionScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentCriteriaProjectionScenarios(EnvironmentDatabase database)
    : CriteriaProjectionScenarios(database);
