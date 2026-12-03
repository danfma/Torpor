using Torpor.Npgsql.Scenarios;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="NpgsqlScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentScenarios(EnvironmentDatabase database) : NpgsqlScenarios(database);
