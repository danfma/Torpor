using Torpor.Npgsql.Scenarios.NativeSql;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="NativeSqlScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentNativeSqlScenarios(EnvironmentDatabase database)
    : NativeSqlScenarios(database);
