using Torpor.Npgsql.Scenarios.Queries;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="DistinctStatementScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentDistinctStatementScenarios(EnvironmentDatabase database)
    : DistinctStatementScenarios(database);
