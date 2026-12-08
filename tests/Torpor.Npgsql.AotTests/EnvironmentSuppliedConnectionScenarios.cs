using Torpor.Npgsql.Scenarios.SuppliedConnection;

namespace Torpor.Npgsql.AotTests;

/// <summary>Runs every scenario of <see cref="SuppliedConnectionScenarios"/> as Native AOT against <c>TORPOR_TEST_PG</c>.</summary>
[InheritsTests]
[SkipWithoutDatabase]
[ClassDataSource<EnvironmentDatabase>(Shared = SharedType.PerTestSession)]
public sealed class EnvironmentSuppliedConnectionScenarios(EnvironmentDatabase database)
    : SuppliedConnectionScenarios(database);
