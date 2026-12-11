using Torpor.Npgsql.Scenarios.SqlQueries;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="SqlQueryScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSqlQueryScenarios(EnvironmentDatabase database)
    : SqlQueryScenarios(database);
